using System.Security.Cryptography;
using System.Text;
using System.Web;
using DomiBase.Domain.Storage;

namespace DomiBase.Application.Storage;

/// <summary>
/// Project-scoped storage orchestration. Authorization is based on the bucket's
/// public/private flag and the caller's authenticated/anonymous role.
/// </summary>
public sealed class StorageService(
    IStorageRepository repository,
    IStorageBackend backend,
    StorageOptions options)
{
    private const int MaxBucketNameLength = 40;
    private const int MaxObjectPathLength = 1024;

    public async Task<IReadOnlyList<StorageBucket>> ListBucketsAsync(
        Guid projectId,
        CancellationToken cancellationToken = default) =>
        await repository.ListBucketsAsync(projectId, cancellationToken);

    public async Task<StorageBucket?> GetBucketAsync(
        Guid projectId,
        string name,
        CancellationToken cancellationToken = default) =>
        await repository.FindBucketAsync(projectId, name, cancellationToken);

    public async Task<StorageResult<StorageBucket>> CreateBucketAsync(
        Guid projectId,
        string name,
        bool publicAccess,
        CancellationToken cancellationToken = default)
    {
        var normalized = NormalizeBucketName(name);
        if (normalized.Succeeded == false)
        {
            return StorageResult<StorageBucket>.Fail(normalized.Code, normalized.Message);
        }

        var existing = await repository.FindBucketAsync(projectId, normalized.Value!, cancellationToken);
        if (existing is not null)
        {
            return StorageResult<StorageBucket>.Fail("BUCKET_ALREADY_EXISTS", "A bucket with this name already exists.");
        }

        var bucket = new StorageBucket
        {
            ProjectId = projectId,
            Name = normalized.Value!,
            PublicAccess = publicAccess
        };

        await repository.CreateBucketAsync(bucket, cancellationToken);
        return StorageResult<StorageBucket>.Ok(bucket);
    }

    public async Task<StorageResult<bool>> DeleteBucketAsync(
        Guid projectId,
        Guid bucketId,
        CancellationToken cancellationToken = default)
    {
        var bucket = await ResolveBucketForControlAsync(projectId, bucketId, cancellationToken);
        if (bucket is null)
        {
            return StorageResult<bool>.Fail("BUCKET_NOT_FOUND", "Bucket not found.");
        }

        // Borrar también los archivos físicos: la cascada EF solo limpia metadatos.
        var objects = await repository.ListObjectsAsync(bucket.Id, null, cancellationToken);
        foreach (var obj in objects)
        {
            await backend.DeleteAsync(projectId, bucket.Name, obj.Path, cancellationToken);
        }

        var deleted = await repository.DeleteBucketAsync(projectId, bucketId, cancellationToken);
        return deleted
            ? StorageResult<bool>.Ok(true)
            : StorageResult<bool>.Fail("BUCKET_NOT_FOUND", "Bucket not found.");
    }

    // Operaciones de la Control Plane (panel del propietario). La autorización es la
    // sesión administrativa, no el rol público/autenticado del Runtime: se delega en
    // los métodos por nombre con isAuthenticated: true tras resolver el bucket del proyecto.

    public async Task<StorageResult<IReadOnlyList<StorageObject>>> ListObjectsForControlAsync(
        Guid projectId,
        Guid bucketId,
        string? prefix,
        CancellationToken cancellationToken = default)
    {
        var bucket = await ResolveBucketForControlAsync(projectId, bucketId, cancellationToken);
        if (bucket is null)
        {
            return StorageResult<IReadOnlyList<StorageObject>>.Fail("BUCKET_NOT_FOUND", "Bucket not found.");
        }

        return await ListObjectsAsync(projectId, bucket.Name, prefix, isAuthenticated: true, cancellationToken);
    }

    public async Task<StorageResult<StorageObject>> UploadForControlAsync(
        Guid projectId,
        Guid bucketId,
        string path,
        string? contentType,
        Stream content,
        CancellationToken cancellationToken = default)
    {
        var bucket = await ResolveBucketForControlAsync(projectId, bucketId, cancellationToken);
        if (bucket is null)
        {
            return StorageResult<StorageObject>.Fail("BUCKET_NOT_FOUND", "Bucket not found.");
        }

        return await UploadAsync(projectId, bucket.Name, path, contentType, content, isAuthenticated: true, cancellationToken);
    }

    public async Task<StorageResult<Stream?>> DownloadForControlAsync(
        Guid projectId,
        Guid bucketId,
        string path,
        CancellationToken cancellationToken = default)
    {
        var bucket = await ResolveBucketForControlAsync(projectId, bucketId, cancellationToken);
        if (bucket is null)
        {
            return StorageResult<Stream?>.Fail("BUCKET_NOT_FOUND", "Bucket not found.");
        }

        return await DownloadAsync(projectId, bucket.Name, path, isAuthenticated: true, cancellationToken);
    }

    public async Task<StorageResult<bool>> DeleteObjectForControlAsync(
        Guid projectId,
        Guid bucketId,
        string path,
        CancellationToken cancellationToken = default)
    {
        var bucket = await ResolveBucketForControlAsync(projectId, bucketId, cancellationToken);
        if (bucket is null)
        {
            return StorageResult<bool>.Fail("BUCKET_NOT_FOUND", "Bucket not found.");
        }

        return await DeleteAsync(projectId, bucket.Name, path, isAuthenticated: true, cancellationToken);
    }

    public async Task<StorageResult<string>> CreateSignedUrlForControlAsync(
        Guid projectId,
        Guid bucketId,
        string path,
        TimeSpan expiresIn,
        CancellationToken cancellationToken = default)
    {
        var bucket = await ResolveBucketForControlAsync(projectId, bucketId, cancellationToken);
        if (bucket is null)
        {
            return StorageResult<string>.Fail("BUCKET_NOT_FOUND", "Bucket not found.");
        }

        return CreateSignedUrl(projectId, bucket.Name, path, expiresIn);
    }

    private async Task<StorageBucket?> ResolveBucketForControlAsync(
        Guid projectId,
        Guid bucketId,
        CancellationToken cancellationToken)
    {
        var bucket = await repository.GetBucketAsync(bucketId, cancellationToken);
        // Un bucket de otro proyecto es indistinguible de uno inexistente.
        return bucket is not null && bucket.ProjectId == projectId ? bucket : null;
    }

    public async Task<StorageResult<IReadOnlyList<StorageObject>>> ListObjectsAsync(
        Guid projectId,
        string bucketName,
        string? prefix,
        bool isAuthenticated,
        CancellationToken cancellationToken = default)
    {
        var bucket = await repository.FindBucketAsync(projectId, bucketName, cancellationToken);
        if (bucket is null)
        {
            return StorageResult<IReadOnlyList<StorageObject>>.Fail("BUCKET_NOT_FOUND", "Bucket not found.");
        }

        if (!CanRead(bucket, isAuthenticated))
        {
            return StorageResult<IReadOnlyList<StorageObject>>.Fail("FORBIDDEN", "Not authorized to list this bucket.");
        }

        var objects = await repository.ListObjectsAsync(bucket.Id, prefix, cancellationToken);
        return StorageResult<IReadOnlyList<StorageObject>>.Ok(objects);
    }

    public async Task<StorageResult<StorageObject>> UploadAsync(
        Guid projectId,
        string bucketName,
        string path,
        string? contentType,
        Stream content,
        bool isAuthenticated,
        CancellationToken cancellationToken = default)
    {
        var normalizedPath = NormalizeObjectPath(path);
        if (normalizedPath.Succeeded == false)
        {
            return StorageResult<StorageObject>.Fail(normalizedPath.Code, normalizedPath.Message);
        }

        var bucket = await repository.FindBucketAsync(projectId, bucketName, cancellationToken);
        if (bucket is null)
        {
            return StorageResult<StorageObject>.Fail("BUCKET_NOT_FOUND", "Bucket not found.");
        }

        if (!CanWrite(bucket, isAuthenticated))
        {
            return StorageResult<StorageObject>.Fail("FORBIDDEN", "Not authorized to upload to this bucket.");
        }

        StorageWriteResult writeResult;
        try
        {
            writeResult = await backend.WriteAsync(
                projectId,
                bucket.Name,
                normalizedPath.Value!,
                content,
                options.MaxObjectSizeBytes,
                cancellationToken);
        }
        catch (StorageException exception)
        {
            return StorageResult<StorageObject>.Fail(exception.Code, exception.Message);
        }

        var obj = new StorageObject
        {
            BucketId = bucket.Id,
            Path = normalizedPath.Value!,
            ContentType = string.IsNullOrWhiteSpace(contentType) ? InferContentType(normalizedPath.Value!) : contentType,
            Size = writeResult.Size,
            Etag = writeResult.Etag
        };

        await repository.UpsertObjectAsync(obj, cancellationToken);
        return StorageResult<StorageObject>.Ok(obj);
    }

    public async Task<StorageResult<Stream?>> DownloadAsync(
        Guid projectId,
        string bucketName,
        string path,
        bool isAuthenticated,
        CancellationToken cancellationToken = default)
    {
        var normalizedPath = NormalizeObjectPath(path);
        if (normalizedPath.Succeeded == false)
        {
            return StorageResult<Stream?>.Fail(normalizedPath.Code, normalizedPath.Message);
        }

        var bucket = await repository.FindBucketAsync(projectId, bucketName, cancellationToken);
        if (bucket is null)
        {
            return StorageResult<Stream?>.Fail("BUCKET_NOT_FOUND", "Bucket not found.");
        }

        if (!CanRead(bucket, isAuthenticated))
        {
            return StorageResult<Stream?>.Fail("FORBIDDEN", "Not authorized to read this bucket.");
        }

        var obj = await repository.FindObjectAsync(bucket.Id, normalizedPath.Value!, cancellationToken);
        if (obj is null)
        {
            return StorageResult<Stream?>.Fail("OBJECT_NOT_FOUND", "Object not found.");
        }

        var stream = await backend.ReadAsync(projectId, bucket.Name, normalizedPath.Value!, cancellationToken);
        if (stream is null)
        {
            return StorageResult<Stream?>.Fail("OBJECT_NOT_FOUND", "Object not found.");
        }

        return StorageResult<Stream?>.Ok(stream, obj);
    }

    public async Task<StorageResult<bool>> DeleteAsync(
        Guid projectId,
        string bucketName,
        string path,
        bool isAuthenticated,
        CancellationToken cancellationToken = default)
    {
        var normalizedPath = NormalizeObjectPath(path);
        if (normalizedPath.Succeeded == false)
        {
            return StorageResult<bool>.Fail(normalizedPath.Code, normalizedPath.Message);
        }

        var bucket = await repository.FindBucketAsync(projectId, bucketName, cancellationToken);
        if (bucket is null)
        {
            return StorageResult<bool>.Fail("BUCKET_NOT_FOUND", "Bucket not found.");
        }

        if (!CanWrite(bucket, isAuthenticated))
        {
            return StorageResult<bool>.Fail("FORBIDDEN", "Not authorized to delete from this bucket.");
        }

        var deletedMeta = await repository.DeleteObjectAsync(bucket.Id, normalizedPath.Value!, cancellationToken);
        var deletedBytes = await backend.DeleteAsync(projectId, bucket.Name, normalizedPath.Value!, cancellationToken);

        if (!deletedMeta && !deletedBytes)
        {
            return StorageResult<bool>.Fail("OBJECT_NOT_FOUND", "Object not found.");
        }

        return StorageResult<bool>.Ok(true);
    }

    public async Task<StorageResult<StorageObject>> MoveAsync(
        Guid projectId,
        string bucketName,
        string? from,
        string? to,
        bool overwrite,
        bool isAuthenticated,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(to))
        {
            return StorageResult<StorageObject>.Fail("INVALID_OBJECT_PATH", "Object path is invalid.");
        }

        var normalizedFrom = NormalizeObjectPath(from);
        if (normalizedFrom.Succeeded == false)
        {
            return StorageResult<StorageObject>.Fail(normalizedFrom.Code, normalizedFrom.Message);
        }

        var normalizedTo = NormalizeObjectPath(to);
        if (normalizedTo.Succeeded == false)
        {
            return StorageResult<StorageObject>.Fail(normalizedTo.Code, normalizedTo.Message);
        }

        if (string.Equals(normalizedFrom.Value, normalizedTo.Value, StringComparison.Ordinal))
        {
            return StorageResult<StorageObject>.Fail("INVALID_MOVE", "Source and destination paths must be different.");
        }

        var bucket = await repository.FindBucketAsync(projectId, bucketName, cancellationToken);
        if (bucket is null)
        {
            return StorageResult<StorageObject>.Fail("BUCKET_NOT_FOUND", "Bucket not found.");
        }

        if (!CanWrite(bucket, isAuthenticated))
        {
            return StorageResult<StorageObject>.Fail("FORBIDDEN", "Not authorized to move objects in this bucket.");
        }

        var source = await repository.FindObjectAsync(bucket.Id, normalizedFrom.Value!, cancellationToken);
        if (source is null)
        {
            return StorageResult<StorageObject>.Fail("OBJECT_NOT_FOUND", "Object not found.");
        }

        var destination = await repository.FindObjectAsync(bucket.Id, normalizedTo.Value!, cancellationToken);
        if (destination is not null && !overwrite)
        {
            return StorageResult<StorageObject>.Fail("OBJECT_ALREADY_EXISTS", "An object already exists at the destination path.");
        }

        bool moved;
        try
        {
            moved = await backend.MoveAsync(
                projectId,
                bucket.Name,
                normalizedFrom.Value!,
                bucket.Name,
                normalizedTo.Value!,
                overwrite,
                cancellationToken);
        }
        catch (StorageException exception)
        {
            return StorageResult<StorageObject>.Fail(exception.Code, exception.Message);
        }

        if (!moved)
        {
            return StorageResult<StorageObject>.Fail("OBJECT_NOT_FOUND", "Object not found.");
        }

        var movedObject = new StorageObject
        {
            BucketId = bucket.Id,
            Path = normalizedTo.Value!,
            ContentType = source.ContentType,
            Size = source.Size,
            Etag = source.Etag
        };

        var stored = await repository.UpsertObjectAsync(movedObject, cancellationToken);
        await repository.DeleteObjectAsync(bucket.Id, normalizedFrom.Value!, cancellationToken);
        return StorageResult<StorageObject>.Ok(stored);
    }

    public async Task<StorageResult<StorageObject>> MoveForControlAsync(
        Guid projectId,
        Guid bucketId,
        string? from,
        string? to,
        bool overwrite,
        CancellationToken cancellationToken = default)
    {
        var bucket = await ResolveBucketForControlAsync(projectId, bucketId, cancellationToken);
        if (bucket is null)
        {
            return StorageResult<StorageObject>.Fail("BUCKET_NOT_FOUND", "Bucket not found.");
        }

        return await MoveAsync(projectId, bucket.Name, from, to, overwrite, isAuthenticated: true, cancellationToken);
    }

    public StorageResult<string> CreateSignedUrl(
        Guid projectId,
        string bucketName,
        string path,
        TimeSpan expiresIn)
    {
        var normalizedPath = NormalizeObjectPath(path);
        if (normalizedPath.Succeeded == false)
        {
            return StorageResult<string>.Fail(normalizedPath.Code, normalizedPath.Message);
        }

        if (expiresIn <= TimeSpan.Zero || expiresIn > TimeSpan.FromDays(7))
        {
            return StorageResult<string>.Fail("INVALID_EXPIRATION", "Expiration must be between 1 second and 7 days.");
        }

        var expiresAt = DateTimeOffset.UtcNow.Add(expiresIn);
        var signature = Sign(projectId, bucketName, normalizedPath.Value!, expiresAt);

        var builder = new StringBuilder();
        builder.Append($"/storage/v1/{HttpUtility.UrlEncode(bucketName)}/{normalizedPath.Value!}");
        builder.Append($"?expires={expiresAt.ToUnixTimeSeconds()}");
        builder.Append($"&signature={signature}");
        // The project id is already inside the HMAC payload; including it in the
        // query lets the Runtime validate the signature without an API key (for
        // example when the URL is opened directly in a browser).
        builder.Append($"&project={projectId:N}");

        return StorageResult<string>.Ok(builder.ToString());
    }

    public StorageResult<bool> ValidateSignedUrl(
        Guid projectId,
        string bucketName,
        string path,
        long expiresUnix,
        string signature)
    {
        if (expiresUnix <= 0)
        {
            return StorageResult<bool>.Fail("INVALID_SIGNATURE", "The signed URL signature is invalid.");
        }

        var expiresAt = DateTimeOffset.FromUnixTimeSeconds(expiresUnix);
        if (expiresAt <= DateTimeOffset.UtcNow)
        {
            return StorageResult<bool>.Fail("SIGNED_URL_EXPIRED", "The signed URL has expired.");
        }

        var expected = Sign(projectId, bucketName, path, expiresAt);
        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(expected),
                Encoding.UTF8.GetBytes(signature)))
        {
            return StorageResult<bool>.Fail("INVALID_SIGNATURE", "The signed URL signature is invalid.");
        }

        return StorageResult<bool>.Ok(true);
    }

    private static bool CanRead(StorageBucket bucket, bool isAuthenticated) =>
        bucket.PublicAccess || isAuthenticated;

    private static bool CanWrite(StorageBucket bucket, bool isAuthenticated) =>
        isAuthenticated;

    private static StorageResult<string> NormalizeBucketName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > MaxBucketNameLength)
        {
            return StorageResult<string>.Fail("INVALID_BUCKET_NAME", "Bucket name must be between 1 and 40 characters.");
        }

        var normalized = name.Trim().ToLowerInvariant();

        if (!normalized.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
        {
            return StorageResult<string>.Fail("INVALID_BUCKET_NAME", "Bucket name may only contain lowercase letters, digits and hyphens.");
        }

        if (normalized.StartsWith('-') || normalized.EndsWith('-'))
        {
            return StorageResult<string>.Fail("INVALID_BUCKET_NAME", "Bucket name must not start or end with a hyphen.");
        }

        return StorageResult<string>.Ok(normalized);
    }

    private static StorageResult<string> NormalizeObjectPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > MaxObjectPathLength)
        {
            return StorageResult<string>.Fail("INVALID_OBJECT_PATH", "Object path is invalid.");
        }

        var normalized = path.Trim().Replace('\\', '/').TrimStart('/');

        if (normalized.Contains("..", StringComparison.Ordinal))
        {
            return StorageResult<string>.Fail("INVALID_OBJECT_PATH", "Object path cannot contain parent references.");
        }

        if (string.IsNullOrWhiteSpace(normalized))
        {
            return StorageResult<string>.Fail("INVALID_OBJECT_PATH", "Object path is invalid.");
        }

        return StorageResult<string>.Ok(normalized);
    }

    private static string InferContentType(string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        return extension switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".gif" => "image/gif",
            ".svg" => "image/svg+xml",
            ".webp" => "image/webp",
            ".pdf" => "application/pdf",
            ".txt" => "text/plain",
            ".md" => "text/markdown",
            ".json" => "application/json",
            ".csv" => "text/csv",
            _ => "application/octet-stream"
        };
    }

    private string Sign(Guid projectId, string bucket, string path, DateTimeOffset expiresAt)
    {
        var payload = $"{projectId:N}:{bucket}:{path}:{expiresAt.ToUnixTimeSeconds()}";
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(options.SigningKey));
        var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}

public sealed class StorageResult<T>
{
    public bool Succeeded { get; }

    public T? Value { get; }

    public StorageObject? Object { get; }

    public string Code { get; }

    public string Message { get; }

    private StorageResult(T? value, StorageObject? obj, bool succeeded, string code, string message)
    {
        Value = value;
        Object = obj;
        Succeeded = succeeded;
        Code = code;
        Message = message;
    }

    public static StorageResult<T> Ok(T value, StorageObject? obj = null) =>
        new(value, obj, true, string.Empty, string.Empty);

    public static StorageResult<T> Fail(string code, string message) =>
        new(default, null, false, code, message);
}
