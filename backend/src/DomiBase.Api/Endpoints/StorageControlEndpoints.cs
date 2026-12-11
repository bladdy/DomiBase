using System.Globalization;
using DomiBase.Api.Contracts;
using DomiBase.Api.Http;
using DomiBase.Application.Projects;
using DomiBase.Application.Storage;
using DomiBase.Infrastructure.Runtime;

namespace DomiBase.Api.Endpoints;

/// <summary>
/// Control Plane endpoints for project storage buckets and objects.
/// The owner admin session authorizes every operation; project scope always
/// comes from the route.
/// </summary>
public static class StorageControlEndpoints
{
    public static IEndpointRouteBuilder MapStorageControlEndpoints(this IEndpointRouteBuilder app, bool enabled)
    {
        if (!enabled)
        {
            // When disabled the routes are not mapped at all, so they answer 404.
            return app;
        }

        var group = app.MapGroup("/api/v1/projects/{projectId:guid}/buckets").WithTags("Storage Control");

        group.MapGet("", async (Guid projectId, StorageService service, CancellationToken cancellationToken) =>
        {
            var result = await service.ListBucketsAsync(projectId, cancellationToken);
            return Results.Ok(result.Select(BucketResponse.From));
        });

        group.MapPost("", async (Guid projectId, CreateBucketRequest request, StorageService service, CancellationToken cancellationToken) =>
        {
            var result = await service.CreateBucketAsync(projectId, request.Name, request.PublicAccess, cancellationToken);
            return MapResult(result, bucket => Results.Created($"/api/v1/projects/{projectId}/buckets/{bucket.Id}", BucketResponse.From(bucket)));
        });

        group.MapDelete("/{bucketId:guid}", async (Guid projectId, Guid bucketId, StorageService service, CancellationToken cancellationToken) =>
        {
            var result = await service.DeleteBucketAsync(projectId, bucketId, cancellationToken);
            return MapResult(result, _ => Results.NoContent());
        });

        group.MapGet("/{bucketId:guid}/objects", async (Guid projectId, Guid bucketId, string? prefix, StorageService service, CancellationToken cancellationToken) =>
        {
            var result = await service.ListObjectsForControlAsync(projectId, bucketId, prefix, cancellationToken);
            return MapResult(result, objects => Results.Ok(objects.Select(ObjectResponse.From)));
        });

        group.MapPost("/{bucketId:guid}/move", async (Guid projectId, Guid bucketId, MoveObjectRequest request, StorageService service, CancellationToken cancellationToken) =>
        {
            var result = await service.MoveForControlAsync(
                projectId, bucketId, request.From, request.To, request.Overwrite ?? false, cancellationToken);
            return MapObjectResult(result, obj => Results.Ok(ObjectResponse.From(obj)));
        });

        group.MapPost("/{bucketId:guid}/objects/{*path}", UploadObjectAsync);
        group.MapGet("/{bucketId:guid}/objects/{*path}", DownloadObjectAsync);
        group.MapDelete("/{bucketId:guid}/objects/{*path}", DeleteObjectAsync);
        group.MapPost("/{bucketId:guid}/signed/{*path}", CreateSignedUrlAsync);

        return app;
    }

    private static async Task<IResult> UploadObjectAsync(
        Guid projectId,
        Guid bucketId,
        string path,
        HttpContext http,
        StorageService storage,
        StorageOptions options,
        CancellationToken cancellationToken)
    {
        var contentLength = http.Request.ContentLength;
        if (contentLength is not null && contentLength > options.MaxObjectSizeBytes)
        {
            return ApiError.Create(
                StatusCodes.Status413PayloadTooLarge,
                "OBJECT_TOO_LARGE",
                $"Object exceeds the maximum size of {options.MaxObjectSizeBytes} bytes.");
        }

        var result = await storage.UploadForControlAsync(
            projectId,
            bucketId,
            path,
            http.Request.ContentType,
            http.Request.Body,
            cancellationToken);
        return MapObjectResult(result, obj => Results.Ok(ObjectResponse.From(obj)));
    }

    private static async Task<IResult> DownloadObjectAsync(
        Guid projectId,
        Guid bucketId,
        string path,
        StorageService storage,
        CancellationToken cancellationToken)
    {
        var result = await storage.DownloadForControlAsync(projectId, bucketId, path, cancellationToken);
        if (!result.Succeeded || result.Value is null)
        {
            return MapObjectError(result);
        }

        var obj = result.Object!;
        return Results.File(
            result.Value,
            contentType: obj.ContentType ?? "application/octet-stream",
            fileDownloadName: Path.GetFileName(path),
            lastModified: obj.UpdatedAt.UtcDateTime);
    }

    private static async Task<IResult> DeleteObjectAsync(
        Guid projectId,
        Guid bucketId,
        string path,
        StorageService storage,
        CancellationToken cancellationToken)
    {
        var result = await storage.DeleteObjectForControlAsync(projectId, bucketId, path, cancellationToken);
        return MapObjectResult(result, _ => Results.NoContent());
    }

    private static async Task<IResult> CreateSignedUrlAsync(
        Guid projectId,
        Guid bucketId,
        string path,
        HttpContext http,
        StorageService storage,
        CancellationToken cancellationToken)
    {
        var expiresText = http.Request.Query["expiresIn"].ToString();
        if (!int.TryParse(expiresText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var expiresSeconds) ||
            expiresSeconds <= 0)
        {
            expiresSeconds = 3600;
        }

        var result = await storage.CreateSignedUrlForControlAsync(
            projectId,
            bucketId,
            path,
            TimeSpan.FromSeconds(expiresSeconds),
            cancellationToken);
        return MapObjectResult(result, url => Results.Ok(new { url }));
    }

    private static IResult MapResult<T>(StorageResult<T> result, Func<T, IResult> onSuccess)
    {
        if (!result.Succeeded || result.Value is null)
        {
            var status = result.Code switch
            {
                "BUCKET_NOT_FOUND" => StatusCodes.Status404NotFound,
                "BUCKET_ALREADY_EXISTS" => StatusCodes.Status409Conflict,
                _ => StatusCodes.Status400BadRequest
            };

            return ApiError.Create(status, result.Code, result.Message);
        }

        return onSuccess(result.Value);
    }

    private static IResult MapObjectResult<T>(StorageResult<T> result, Func<T, IResult> onSuccess)
    {
        if (!result.Succeeded || result.Value is null)
        {
            return MapObjectError(result);
        }

        return onSuccess(result.Value);
    }

    private static IResult MapObjectError<T>(StorageResult<T> result)
    {
        var status = result.Code switch
        {
            "BUCKET_NOT_FOUND" or "OBJECT_NOT_FOUND" => StatusCodes.Status404NotFound,
            "OBJECT_ALREADY_EXISTS" => StatusCodes.Status409Conflict,
            "OBJECT_TOO_LARGE" => StatusCodes.Status413PayloadTooLarge,
            _ => StatusCodes.Status400BadRequest
        };

        return ApiError.Create(status, result.Code, result.Message);
    }
}

public sealed record CreateBucketRequest(string Name, bool PublicAccess);

/// <summary>Move within a bucket. The segment name `move` is reserved at bucket root.</summary>
public sealed record MoveObjectRequest(string? From, string? To, bool? Overwrite);

public sealed record BucketResponse(Guid Id, string Name, bool PublicAccess, DateTimeOffset CreatedAt)
{
    public static BucketResponse From(Domain.Storage.StorageBucket bucket) => new(
        bucket.Id,
        bucket.Name,
        bucket.PublicAccess,
        bucket.CreatedAt);
}
