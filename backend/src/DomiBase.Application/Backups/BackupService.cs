using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DomiBase.Application.Projects;
using DomiBase.Application.Schema;
using DomiBase.Domain.Auditing;
using DomiBase.Domain.Backups;
using DomiBase.Domain.Projects;
using Microsoft.Extensions.Logging;

namespace DomiBase.Application.Backups;

/// <summary>
/// Control Plane orchestration for logical backups. Project databases are resolved only from
/// trusted metadata, tools run under the derived owner role, and neither SQL, credentials nor
/// dump bytes are ever accepted from or returned to the caller.
/// </summary>
public sealed class BackupService(
    IProjectRepository repository,
    ProjectSchemaResolver resolver,
    IBackupStore store,
    IPgToolRunner runner,
    IProjectDatabaseCoordinator coordinator,
    BackupOptions options,
    ILogger<BackupService> logger)
{
    public const string RestoreConfirmationHeader = "X-DomiBase-Confirm";

    public async Task<ControlResult<BackupResponse>> CreateAsync(
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        var resolved = await resolver.ResolveAsync(projectId, cancellationToken);
        if (resolved.Error is not null)
        {
            return FromError<BackupResponse>(resolved.Error);
        }

        var names = resolved.Names!;
        var lease = await coordinator.TryAcquireAsync(names.DatabaseName, cancellationToken);
        if (!lease.Acquired)
        {
            return ControlResult<BackupResponse>.Fail(
                ControlErrorCode.Conflict,
                "Another backup or restore is already in progress for this project.",
                "Retry once the current operation has finished.");
        }

        var backupId = Guid.CreateVersion7();
        string? tempPath = null;
        try
        {
            tempPath = store.CreateTempPath(projectId, backupId);
            PgToolResult toolResult;
            await using (var output = await store.OpenWriteAsync(tempPath, cancellationToken))
            {
                toolResult = await runner.RunAsync(
                    new PgToolInvocation(
                        options.PgDumpPath,
                        PgToolArguments.BuildDump(ToolConnection(), names.DatabaseName),
                        ToolConnection(),
                        names.OwnerRole,
                        StandardInput: null,
                        StandardOutput: output),
                    cancellationToken);
            }

            if (toolResult.ExitCode != 0)
            {
                logger.LogError(
                    "Backup failed for project {ProjectId}: tool exit code {ExitCode}.",
                    projectId,
                    toolResult.ExitCode);
                await AuditAsync(
                    "project.backup.failed",
                    projectId,
                    new { backupId, exitCode = toolResult.ExitCode },
                    cancellationToken);
                return ControlResult<BackupResponse>.Fail(
                    ControlErrorCode.Conflict,
                    "The backup could not be created.",
                    "Verify the backup tool configuration and available disk space.");
            }

            var (size, sha256) = await store.InspectAsync(tempPath, cancellationToken);
            if (size == 0 || size > options.MaxBackupBytes)
            {
                return ControlResult<BackupResponse>.Fail(
                    ControlErrorCode.Conflict,
                    "The backup file is outside the configured size limits.",
                    "No metadata was recorded for this attempt.");
            }

            var relativePath = RelativePath(projectId, backupId);
            await store.CommitAsync(tempPath, relativePath, cancellationToken);
            tempPath = null;

            var backup = new ProjectBackup
            {
                Id = backupId,
                ProjectId = projectId,
                FileName = relativePath,
                Format = "custom",
                SizeBytes = size,
                Sha256 = sha256
            };
            await repository.AddBackupAsync(backup, cancellationToken);
            await AuditAsync(
                "project.backup.created",
                projectId,
                new { backupId, database = names.DatabaseName, sizeBytes = size, sha256 },
                cancellationToken);

            return ControlResult<BackupResponse>.Ok(BackupResponse.From(backup));
        }
        catch (Exception exception) when (IsExpectedFailure(exception))
        {
            logger.LogError(exception, "Backup storage failed for project {ProjectId}.", projectId);
            return ControlResult<BackupResponse>.Fail(
                ControlErrorCode.Conflict,
                "The backup could not be stored.",
                "No metadata was recorded for this attempt.");
        }
        finally
        {
            if (tempPath is not null)
            {
                await TryDeleteAsync(tempPath);
            }

            await lease.DisposeAsync();
        }
    }

    public async Task<ControlResult<IReadOnlyList<BackupResponse>>> ListAsync(
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        if (await repository.FindProjectAsync(projectId, cancellationToken) is null)
        {
            return FromError<IReadOnlyList<BackupResponse>>(NotFound(projectId));
        }

        var backups = await repository.ListBackupsAsync(projectId, cancellationToken);
        return ControlResult<IReadOnlyList<BackupResponse>>.Ok(
            backups.Select(BackupResponse.From).ToList());
    }

    public async Task<ControlResult<BackupDownload>> DownloadAsync(
        Guid projectId,
        Guid backupId,
        CancellationToken cancellationToken = default)
    {
        if (await repository.FindProjectAsync(projectId, cancellationToken) is null)
        {
            return FromError<BackupDownload>(NotFound(projectId));
        }

        var backup = await repository.FindBackupAsync(projectId, backupId, cancellationToken);
        if (backup is null)
        {
            return FromError<BackupDownload>(BackupNotFound(projectId, backupId));
        }

        try
        {
            var content = await store.OpenReadAsync(backup.FileName, cancellationToken);
            return ControlResult<BackupDownload>.Ok(new BackupDownload(
                $"{backup.Id:N}.dump",
                content));
        }
        catch (IOException)
        {
            return FromError<BackupDownload>(BackupNotFound(projectId, backupId));
        }
        catch (UnauthorizedAccessException)
        {
            return FromError<BackupDownload>(BackupNotFound(projectId, backupId));
        }
    }

    public async Task<ControlResult<bool>> DeleteAsync(
        Guid projectId,
        Guid backupId,
        CancellationToken cancellationToken = default)
    {
        if (await repository.FindProjectAsync(projectId, cancellationToken) is null)
        {
            return FromError<bool>(NotFound(projectId));
        }

        var backup = await repository.FindBackupAsync(projectId, backupId, cancellationToken);
        if (backup is null)
        {
            return FromError<bool>(BackupNotFound(projectId, backupId));
        }

        try
        {
            await store.DeleteAsync(backup.FileName, cancellationToken);
        }
        catch (Exception exception) when (IsExpectedFailure(exception))
        {
            logger.LogError(exception, "Backup file deletion failed for {BackupId}.", backupId);
            return ControlResult<bool>.Fail(
                ControlErrorCode.Conflict,
                "The backup file could not be deleted.");
        }

        await repository.RemoveBackupAsync(backup, cancellationToken);
        await AuditAsync("project.backup.deleted", projectId, new { backupId }, cancellationToken);
        return ControlResult<bool>.Ok(true);
    }

    public async Task<ControlResult<RestoreResponse>> RestoreAsync(
        Guid projectId,
        Guid backupId,
        string? confirmSlug,
        CancellationToken cancellationToken = default)
    {
        var resolved = await resolver.ResolveAsync(projectId, cancellationToken);
        if (resolved.Error is not null)
        {
            return FromError<RestoreResponse>(resolved.Error);
        }

        var project = await repository.FindProjectAsync(projectId, cancellationToken);
        if (project is null)
        {
            return FromError<RestoreResponse>(NotFound(projectId));
        }

        if (!string.Equals(confirmSlug, project.Slug, StringComparison.Ordinal))
        {
            return ControlResult<RestoreResponse>.Fail(
                ControlErrorCode.Validation,
                "The restore confirmation does not match the project slug.",
                $"Send {RestoreConfirmationHeader} with the exact project slug.");
        }

        var backup = await repository.FindBackupAsync(projectId, backupId, cancellationToken);
        if (backup is null)
        {
            return FromError<RestoreResponse>(BackupNotFound(projectId, backupId));
        }

        try
        {
            var (size, sha256) = await store.InspectAsync(backup.FileName, cancellationToken);
            if (size != backup.SizeBytes ||
                !CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(sha256),
                    Encoding.UTF8.GetBytes(backup.Sha256)))
            {
                return ControlResult<RestoreResponse>.Fail(
                    ControlErrorCode.Validation,
                    "The backup file failed its integrity check.",
                    "The stored dump does not match its recorded checksum. Restore aborted.");
            }
        }
        catch (Exception exception) when (IsExpectedFailure(exception))
        {
            logger.LogError(exception, "Backup verification failed for {BackupId}.", backupId);
            return ControlResult<RestoreResponse>.Fail(
                ControlErrorCode.Validation,
                "The backup file could not be verified.",
                "Restore aborted before touching the project database.");
        }

        var names = resolved.Names!;
        var lease = await coordinator.TryAcquireAsync(names.DatabaseName, cancellationToken);
        if (!lease.Acquired)
        {
            return ControlResult<RestoreResponse>.Fail(
                ControlErrorCode.Conflict,
                "Another backup or restore is already in progress for this project.",
                "Retry once the current operation has finished.");
        }

        try
        {
            // Provisioning is an existing, non-Ready state: the Runtime rejects traffic while
            // the dump replaces the schema, and no new lifecycle state is introduced.
            await repository.UpdateProjectStatusAsync(projectId, ProjectStatus.Provisioning, null, cancellationToken);
            await AuditAsync(
                "project.backup.restore_started",
                projectId,
                new { backupId, database = names.DatabaseName },
                cancellationToken);
            await coordinator.TerminateOtherConnectionsAsync(names.DatabaseName, cancellationToken);

            PgToolResult toolResult;
            await using (var input = await store.OpenReadAsync(backup.FileName, cancellationToken))
            await using (var discarded = Stream.Null)
            {
                toolResult = await runner.RunAsync(
                    new PgToolInvocation(
                        options.PgRestorePath,
                        PgToolArguments.BuildRestore(ToolConnection(), names.DatabaseName),
                        ToolConnection(),
                        names.OwnerRole,
                        StandardInput: input,
                        StandardOutput: discarded),
                    cancellationToken);
            }

            if (toolResult.ExitCode != 0)
            {
                logger.LogError(
                    "Restore failed for project {ProjectId}: tool exit code {ExitCode}.",
                    projectId,
                    toolResult.ExitCode);
                await repository.UpdateProjectStatusAsync(
                    projectId,
                    ProjectStatus.Failed,
                    $"Restore failed (tool exit code {toolResult.ExitCode}).",
                    CancellationToken.None);
                await AuditAsync(
                    "project.backup.restore_failed",
                    projectId,
                    new { backupId, exitCode = toolResult.ExitCode },
                    CancellationToken.None);
                return ControlResult<RestoreResponse>.Fail(
                    ControlErrorCode.Conflict,
                    "The project database could not be restored.",
                    "The project is in Failed state. Review the backup and retry provisioning if needed.");
            }

            await repository.UpdateProjectStatusAsync(projectId, ProjectStatus.Ready, null, cancellationToken);
            await AuditAsync(
                "project.backup.restored",
                projectId,
                new { backupId, database = names.DatabaseName },
                cancellationToken);
            return ControlResult<RestoreResponse>.Ok(new RestoreResponse(backupId, projectId, ProjectStatus.Ready.ToString()));
        }
        finally
        {
            await lease.DisposeAsync();
        }
    }

    private PgConnectionSettings ToolConnection()
    {
        var settings = coordinator.ConnectionSettings;
        return options.ToolMode == BackupToolMode.Docker
            ? settings with { Host = "127.0.0.1", Port = 5432 }
            : settings;
    }

    private async Task AuditAsync(
        string action,
        Guid projectId,
        object details,
        CancellationToken cancellationToken)
    {
        await repository.AddAuditAsync(
            new AuditEntry
            {
                Actor = ProjectService.AdminActor,
                Action = action,
                TargetType = "project",
                TargetId = projectId.ToString(),
                ProjectId = projectId,
                Details = JsonSerializer.Serialize(details)
            },
            cancellationToken);
        await repository.SaveChangesAsync(cancellationToken);
    }

    private async Task TryDeleteAsync(string path)
    {
        try
        {
            await store.DeleteAsync(path, CancellationToken.None);
        }
        catch (Exception exception) when (IsExpectedFailure(exception))
        {
            logger.LogWarning(exception, "A temporary backup file could not be removed.");
        }
    }

    private static bool IsExpectedFailure(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException;

    private static ControlResult<T> FromError<T>(ControlError error) => ControlResult<T>.Fail(error.Code, error.Message, error.Hint);

    private static ControlError NotFound(Guid projectId) =>
        new(ControlErrorCode.NotFound, $"Project '{projectId}' was not found.");

    private static ControlError BackupNotFound(Guid projectId, Guid backupId) =>
        new(ControlErrorCode.NotFound, $"Backup '{backupId}' was not found for project '{projectId}'.");

    private static string RelativePath(Guid projectId, Guid backupId) =>
        $"{projectId:N}/{backupId:N}.dump";
}

public sealed record BackupResponse(
    Guid Id,
    Guid ProjectId,
    string Format,
    long SizeBytes,
    string Sha256,
    DateTimeOffset CreatedAt)
{
    public static BackupResponse From(ProjectBackup backup) =>
        new(backup.Id, backup.ProjectId, backup.Format, backup.SizeBytes, backup.Sha256, backup.CreatedAt);
}

/// <summary>Streaming download payload; the endpoint owns the returned stream lifetime.</summary>
public sealed record BackupDownload(string FileName, Stream Content);

public sealed record RestoreResponse(Guid BackupId, Guid ProjectId, string Status);
