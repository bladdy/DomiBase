namespace DomiBase.Application.Backups;

/// <summary>
/// Filesystem storage for logical backup dumps. All paths are derived server-side from
/// validated identifiers; client-supplied path text is never accepted.
/// </summary>
public interface IBackupStore
{
    /// <summary>Creates the project directory and returns a full, not-yet-existing temp path.</summary>
    string CreateTempPath(Guid projectId, Guid backupId);

    Task<Stream> OpenWriteAsync(string fullPath, CancellationToken cancellationToken = default);

    Task<Stream> OpenReadAsync(string relativePath, CancellationToken cancellationToken = default);

    /// <summary>Atomically moves the completed temp file to its final relative path.</summary>
    Task CommitAsync(string tempPath, string relativePath, CancellationToken cancellationToken = default);

    Task<(long SizeBytes, string Sha256)> InspectAsync(string relativePath, CancellationToken cancellationToken = default);

    Task DeleteAsync(string relativePath, CancellationToken cancellationToken = default);
}
