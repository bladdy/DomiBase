using DomiBase.Application.Backups;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DomiBase.Infrastructure.Backups;

public static class BackupServiceCollectionExtensions
{
    public static IServiceCollection AddDomiBaseBackups(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var root = configuration["BACKUP_ROOT"];
        if (string.IsNullOrWhiteSpace(root))
        {
            throw new InvalidOperationException(
                "BACKUP_ROOT is not configured. Set it to a dedicated directory outside the repository.");
        }

        var rootPath = Path.GetFullPath(root);
        Directory.CreateDirectory(rootPath);

        var modeValue = configuration["BACKUP_TOOL_MODE"] ?? "process";
        if (!Enum.TryParse<BackupToolMode>(modeValue, ignoreCase: true, out var toolMode) ||
            !Enum.IsDefined(toolMode))
        {
            throw new InvalidOperationException(
                "BACKUP_TOOL_MODE must be 'process' or 'docker'.");
        }

        var container = configuration["BACKUP_DOCKER_CONTAINER"];
        if (toolMode == BackupToolMode.Docker && string.IsNullOrWhiteSpace(container))
        {
            throw new InvalidOperationException(
                "BACKUP_DOCKER_CONTAINER is required when BACKUP_TOOL_MODE is 'docker'.");
        }

        var options = new BackupOptions
        {
            RootPath = rootPath,
            ToolMode = toolMode,
            DockerContainer = container,
            PgDumpPath = configuration["BACKUP_PG_DUMP_PATH"] ?? "pg_dump",
            PgRestorePath = configuration["BACKUP_PG_RESTORE_PATH"] ?? "pg_restore",
            TimeoutSeconds = ReadInt(configuration, "BACKUP_TIMEOUT_SECONDS", BackupOptions.DefaultTimeoutSeconds),
            MaxBackupBytes = ReadLong(configuration, "BACKUP_MAX_BYTES", BackupOptions.DefaultMaxBackupBytes)
        };

        if (options.PgDumpPath.Length == 0 || options.PgRestorePath.Length == 0)
        {
            throw new InvalidOperationException("Backup tool paths cannot be empty.");
        }

        if (options.TimeoutSeconds < BackupOptions.MinTimeoutSeconds ||
            options.TimeoutSeconds > BackupOptions.MaxTimeoutSeconds)
        {
            throw new InvalidOperationException(
                $"BACKUP_TIMEOUT_SECONDS must be between {BackupOptions.MinTimeoutSeconds} and {BackupOptions.MaxTimeoutSeconds}.");
        }

        if (options.MaxBackupBytes < BackupOptions.MinMaxBackupBytes ||
            options.MaxBackupBytes > BackupOptions.MaxMaxBackupBytes)
        {
            throw new InvalidOperationException(
                $"BACKUP_MAX_BYTES must be between {BackupOptions.MinMaxBackupBytes} and {BackupOptions.MaxMaxBackupBytes}.");
        }

        services.AddSingleton(options);
        services.AddSingleton<IBackupStore, FileSystemBackupStore>();
        services.AddSingleton<IPgToolRunner, PgToolRunner>();
        return services;
    }

    private static int ReadInt(IConfiguration configuration, string name, int fallback)
    {
        var value = configuration[name];
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        if (!int.TryParse(value, out var parsed))
        {
            throw new InvalidOperationException($"{name} must be an integer.");
        }

        return parsed;
    }

    private static long ReadLong(IConfiguration configuration, string name, long fallback)
    {
        var value = configuration[name];
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        if (!long.TryParse(value, out var parsed))
        {
            throw new InvalidOperationException($"{name} must be an integer.");
        }

        return parsed;
    }
}
