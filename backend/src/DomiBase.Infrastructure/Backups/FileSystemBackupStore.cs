using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using DomiBase.Application.Backups;

namespace DomiBase.Infrastructure.Backups;

/// <summary>
/// Stores dumps under <c>{root}/{projectId:N}/{backupId:N}.dump</c>. Every path is derived
/// from server-generated GUIDs and validated again before use; client text never reaches the
/// filesystem. Writes are committed with an atomic move so a failed dump is never listable.
/// </summary>
public sealed partial class FileSystemBackupStore(BackupOptions options) : IBackupStore
{
    [GeneratedRegex("^[0-9a-f]{32}/[0-9a-f]{32}\\.dump$")]
    private static partial Regex BackupPathRegex();

    [GeneratedRegex("^[0-9a-f]{32}/[0-9a-f]{32}\\.dump\\.tmp$")]
    private static partial Regex TempPathRegex();

    public string CreateTempPath(Guid projectId, Guid backupId)
    {
        var directory = Path.Combine(options.RootPath, projectId.ToString("N"));
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, backupId.ToString("N") + ".dump.tmp");
    }

    public Task<Stream> OpenWriteAsync(string path, CancellationToken cancellationToken = default) =>
        Task.FromResult<Stream>(new FileStream(
            ResolveTemp(path),
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 64 * 1024,
            useAsync: true));

    public Task<Stream> OpenReadAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        var fullPath = ResolveFinal(relativePath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("The backup file was not found.", fullPath);
        }

        return Task.FromResult<Stream>(new FileStream(
            fullPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 64 * 1024,
            useAsync: true));
    }

    public Task CommitAsync(string tempPath, string relativePath, CancellationToken cancellationToken = default)
    {
        var destination = ResolveFinal(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.Move(ResolveTemp(tempPath), destination, overwrite: false);
        return Task.CompletedTask;
    }

    public async Task<(long SizeBytes, string Sha256)> InspectAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(
            ResolveAny(path),
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 64 * 1024,
            useAsync: true);

        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return (stream.Length, Convert.ToHexString(hash).ToLowerInvariant());
    }

    public Task DeleteAsync(string path, CancellationToken cancellationToken = default)
    {
        var fullPath = ResolveAny(path);
        if (File.Exists(fullPath))
        {
            File.Delete(fullPath);
        }

        return Task.CompletedTask;
    }

    private string ResolveAny(string path) =>
        Path.IsPathRooted(path) ? ResolveTemp(path) : ResolveFinal(path);

    private string ResolveFinal(string path)
    {
        if (!BackupPathRegex().IsMatch(path))
        {
            throw new ArgumentException("Invalid backup path.", nameof(path));
        }

        return Path.GetFullPath(Path.Combine(options.RootPath, path));
    }

    private string ResolveTemp(string path)
    {
        var root = Path.GetFullPath(options.RootPath);
        var prefix = root.EndsWith(Path.DirectorySeparatorChar)
            ? root
            : root + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(path);
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        var relative = full.StartsWith(prefix, comparison) ? full[prefix.Length..] : string.Empty;

        if (!TempPathRegex().IsMatch(relative.Replace('\\', '/')))
        {
            throw new ArgumentException("Invalid temporary backup path.", nameof(path));
        }

        return full;
    }
}
