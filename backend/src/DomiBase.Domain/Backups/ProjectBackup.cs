namespace DomiBase.Domain.Backups;

/// <summary>
/// Metadata for one logical backup of a project database. The dump bytes live in the
/// configured backup root, never in <c>domibase_control</c>. No secret is stored here.
/// </summary>
public sealed class ProjectBackup
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid ProjectId { get; set; }

    /// <summary>Relative, validated path below the backup root.</summary>
    public required string FileName { get; set; }

    /// <summary><c>pg_dump</c> custom format.</summary>
    public required string Format { get; set; }

    public long SizeBytes { get; set; }

    /// <summary>Lowercase hexadecimal SHA-256 of the stored file.</summary>
    public required string Sha256 { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
