using DomiBase.Application.Configuration;
using DomiBase.Application.Storage;
using DomiBase.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DomiBase.Infrastructure.Storage;

public static class StorageServiceCollectionExtensions
{
    public static IServiceCollection AddDomiBaseStorage(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddSingleton(CreateOptions(configuration));
        services.AddScoped<IStorageRepository, EfStorageRepository>();
        services.AddSingleton<IStorageBackend, FileSystemStorageBackend>();
        services.AddScoped<StorageService>();

        return services;
    }

    private static StorageOptions CreateOptions(IConfiguration configuration)
    {
        var root = configuration["STORAGE_ROOT"];
        if (string.IsNullOrWhiteSpace(root))
        {
            root = Path.Combine(AppContext.BaseDirectory, "storage");
        }

        var maxSizeText = configuration["STORAGE_MAX_OBJECT_SIZE_BYTES"];
        if (!long.TryParse(maxSizeText, out var maxSize) || maxSize <= 0)
        {
            maxSize = 10 * 1024 * 1024; // 10 MB default
        }

        var signingKey = configuration["STORAGE_SIGNING_KEY"];
        var storageEnabled = StorageModule.IsEnabled(configuration[StorageModule.ConfigurationKey]);
        var isPlaceholder = string.IsNullOrWhiteSpace(signingKey) ||
            signingKey.Equals("change-me-storage-signing-key", StringComparison.Ordinal) ||
            signingKey.Equals("domibase-storage-local-signing-key-change-me", StringComparison.Ordinal);

        if (storageEnabled && isPlaceholder)
        {
            throw new InvalidOperationException(
                "STORAGE_SIGNING_KEY must be set to a strong secret generated outside Git when DOMIBASE_ENABLE_STORAGE=true.");
        }

        if (string.IsNullOrWhiteSpace(signingKey))
        {
            // Fallback when Storage stays disabled: options are registered but unused.
            signingKey = "domibase-storage-local-signing-key-change-me";
        }

        return new StorageOptions
        {
            RootDirectory = root,
            MaxObjectSizeBytes = maxSize,
            SigningKey = signingKey
        };
    }
}
