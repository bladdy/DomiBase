namespace DomiBase.Application.Backups;

public enum BackupToolMode
{
    /// <summary>Run <c>pg_dump</c>/<c>pg_restore</c> binaries from PATH or configured paths.</summary>
    Process,

    /// <summary>Run the tools inside the local Docker container via <c>docker exec -i</c>.</summary>
    Docker
}

/// <summary>
/// Validated startup configuration for project backups. Fails fast on invalid values;
/// the API never applies migrations or guesses a deployment secret at runtime.
/// </summary>
public sealed class BackupOptions
{
    public const int DefaultTimeoutSeconds = 120;
    public const int MinTimeoutSeconds = 5;
    public const int MaxTimeoutSeconds = 900;
    public const long DefaultMaxBackupBytes = 512L * 1024 * 1024;
    public const long MinMaxBackupBytes = 1024L;
    public const long MaxMaxBackupBytes = 8L * 1024 * 1024 * 1024;

    public required string RootPath { get; init; }

    public BackupToolMode ToolMode { get; init; } = BackupToolMode.Process;

    /// <summary>Required in <see cref="BackupToolMode.Docker"/> mode.</summary>
    public string? DockerContainer { get; init; }

    public string PgDumpPath { get; init; } = "pg_dump";

    public string PgRestorePath { get; init; } = "pg_restore";

    public int TimeoutSeconds { get; init; } = DefaultTimeoutSeconds;

    public long MaxBackupBytes { get; init; } = DefaultMaxBackupBytes;
}
