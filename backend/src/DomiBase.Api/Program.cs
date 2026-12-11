using System.Threading.RateLimiting;
using DomiBase.Api.ControlPlane;
using DomiBase.Api.Endpoints;
using DomiBase.Api.Http;
using DomiBase.Api.Security;
using DomiBase.Application.Backups;
using DomiBase.Application.Configuration;
using DomiBase.Application.Functions;
using DomiBase.Application.Runtime;
using DomiBase.Infrastructure;
using DomiBase.Infrastructure.Backups;
using DomiBase.Infrastructure.Configuration;
using DomiBase.Infrastructure.Functions;
using DomiBase.Infrastructure.Runtime;
using DomiBase.Infrastructure.Storage;
using DomiBase.Provisioning;
using DomiBase.Provisioning.Catalog;
using Microsoft.AspNetCore.Http.Features;

var builder = WebApplication.CreateBuilder(args);

// Local development only: fill missing configuration from the nearest .env file.
// Real environment variables and appsettings always win.
builder.Configuration.AddDomiBaseDotEnv(builder.Environment.ContentRootPath);

// Retired capabilities (Functions, Realtime, extensions, global audit) stay in the
// codebase but are not part of the supported product.
// Disabled by default: when off, their routes are never mapped and answer 404.
var legacyModulesEnabled = LegacyModules.IsEnabled(
    builder.Configuration[LegacyModules.ConfigurationKey]);

// End-user authentication per project is part of the supported surface. It has its own
// switch so it can be disabled without touching the retired capabilities.
var authEnabled = AuthModule.IsEnabled(
    builder.Configuration[AuthModule.ConfigurationKey]);

// Storage is a supported surface with its own opt-in switch, independent of the
// legacy flag. Disabled by default: neither the Control nor the Runtime routes map.
var storageEnabled = StorageModule.IsEnabled(
    builder.Configuration[StorageModule.ConfigurationKey]);

builder.Services.AddDomiBaseInfrastructure(builder.Configuration);
builder.Services.AddDomiBaseProvisioning(builder.Configuration);
builder.Services.AddDomiBaseProjectCatalog();
builder.Services.AddDomiBaseAdminAuthentication(builder.Configuration);
builder.Services.AddDomiBaseControlPlane(builder.Configuration);

var runtimeOptions = RuntimeServiceCollectionExtensions.CreateRuntimeOptions(builder.Configuration);
builder.Services.AddDomiBaseRuntime(builder.Configuration, runtimeOptions);
builder.Services.AddDomiBaseStorage(builder.Configuration);
builder.Services.AddDomiBaseFunctions(builder.Configuration);
builder.Services.AddDomiBaseBackups(builder.Configuration);

builder.Services.AddOpenApi();

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    // Panel login is public but strictly bounded per client address.
    options.AddPolicy("admin-login", httpContext =>
    {
        var partitionKey = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 10,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        });
    });

    // RuntimeResolutionMiddleware runs first: valid keys share one project partition,
    // while invalid or missing keys are limited per client address with default quotas.
    options.AddPolicy("runtime", httpContext =>
    {
        var resolution = httpContext.Items.TryGetValue(
            RuntimeRequestResolution.HttpItemKey,
            out var stored) &&
            stored is RuntimeRequestResolution candidate
                ? candidate
                : null;

        var project = resolution?.Result.Context;
        var permits = project?.RateLimitPermits ?? runtimeOptions.RateLimitPermits;
        var windowSeconds = project?.RateLimitWindowSeconds ?? runtimeOptions.RateLimitWindowSeconds;

        // Never include the API key value in a partition key or log. Limits are part of the
        // key so changing an override starts a fresh window instead of inheriting an old one.
        var partitionKey = project is not null
            ? RuntimeRateLimitPartition.ForProject(project.ProjectId, permits, windowSeconds)
            : RuntimeRateLimitPartition.ForAddress(httpContext.Connection.RemoteIpAddress?.ToString());

        return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permits,
            Window = TimeSpan.FromSeconds(windowSeconds),
            QueueLimit = 0,
            AutoReplenishment = true
        });
    });

    options.OnRejected = async (context, cancellationToken) =>
    {
        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        await ApiError.Create(
                StatusCodes.Status429TooManyRequests,
                "RATE_LIMITED",
                "Too many requests. Retry later.")
            .ExecuteAsync(context.HttpContext);
    };
});

const string RuntimeCorsPolicy = "runtime";
var allowedOrigins = builder.Configuration["DOMIBASE_CORS_ORIGINS"]?
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

builder.Services.AddCors(options =>
{
    options.AddPolicy(RuntimeCorsPolicy, policy =>
    {
        if (allowedOrigins is { Length: > 0 })
        {
            policy.WithOrigins(allowedOrigins);
        }
        else if (builder.Environment.IsDevelopment())
        {
            // Astro dev server default port. CORS is a browser control, not authorization.
            policy.WithOrigins("http://localhost:4321");
        }

        policy.AllowAnyHeader().AllowAnyMethod();
    });
});

var app = builder.Build();

app.Logger.LogInformation(
    "Legacy modules are {LegacyModulesState}. Auth is {AuthState}. Storage is {StorageState}.",
    legacyModulesEnabled ? "enabled" : "disabled",
    authEnabled ? "enabled" : "disabled",
    storageEnabled ? "enabled" : "disabled");

app.UseMiddleware<ErrorHandlingMiddleware>();
app.UseCors(RuntimeCorsPolicy);
app.UseDomiBaseAdminAuthentication();

var functionOptions = app.Services.GetRequiredService<FunctionOptions>();

app.UseMiddleware<RuntimeResolutionMiddleware>();
app.UseRateLimiter();

// Runtime payload limit: bounded request bodies keep a single request from exhausting memory.
app.Use(async (context, next) =>
{
    var isRuntimeData = context.Request.Path.StartsWithSegments("/rest/v1");
    var isFunctionInvocation = legacyModulesEnabled &&
        context.Request.Path.StartsWithSegments("/functions/v1");
    var isAuthEndpoint = authEnabled &&
        context.Request.Path.StartsWithSegments("/auth/v1");
    if (isRuntimeData || isFunctionInvocation || isAuthEndpoint)
    {
        var maxBodyBytes = isFunctionInvocation ? functionOptions.MaxInputBytes : runtimeOptions.MaxBodyBytes;
        var sizeFeature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (sizeFeature is { IsReadOnly: false })
        {
            sizeFeature.MaxRequestBodySize = maxBodyBytes;
        }

        var length = context.Request.ContentLength;
        if (length is not null && length > maxBodyBytes)
        {
            await ApiError.Create(
                    StatusCodes.Status413PayloadTooLarge,
                    "PAYLOAD_TOO_LARGE",
                    "The request body is too large.")
                .ExecuteAsync(context);
            return;
        }
    }

    await next(context);
});

app.MapSystemEndpoints();
app.MapControlEndpoints();
app.MapSchemaControlEndpoints();
app.MapDataPreviewControlEndpoints();
app.MapDataEditorControlEndpoints();
app.MapSqlQueryControlEndpoints();
app.MapMigrationControlEndpoints();
app.MapBackupControlEndpoints();
app.MapAdminAuthEndpoints();
app.MapAuthAdminEndpoints(authEnabled);
app.MapRuntimeEndpoints();

if (legacyModulesEnabled)
{
    // Retired administrative surface: extensions and audit.
    app.MapExtensionControlEndpoints();
    app.MapAuditControlEndpoints();

    // Retired runtime surface: functions and realtime. Auth and Storage each
    // respect their own dedicated flag below.
}

app.MapAuthEndpoints(authEnabled);
app.MapStorageControlEndpoints(storageEnabled);
app.MapStorageRuntimeEndpoints(storageEnabled);

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.Run();

/// <summary>Exposed for WebApplicationFactory-based tests.</summary>
public partial class Program
{
}
