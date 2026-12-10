using System.Text.RegularExpressions;

namespace DomiBase.Application.Backups;

/// <summary>PostgreSQL connection settings used by the dump/restore child process.</summary>
public sealed record PgConnectionSettings(string Host, int Port, string Username, string Password);

/// <summary>
/// One invocation of a PostgreSQL client tool. The password is passed only through the
/// process environment (<c>PGPASSWORD</c>), never in arguments, logs or audit rows.
/// </summary>
public sealed record PgToolInvocation(
    string Program,
    IReadOnlyList<string> Arguments,
    PgConnectionSettings Connection,
    string OwnerRole,
    Stream? StandardInput,
    Stream StandardOutput);

public sealed record PgToolResult(int ExitCode, string Error);

/// <summary>Removes credentials from tool diagnostics before they can reach logs or clients.</summary>
public static class PgToolError
{
    public const int MaxLength = 2000;

    public static string Redact(string? text, string secret)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var sanitized = string.IsNullOrEmpty(secret)
            ? text
            : text.Replace(secret, "[redacted]", StringComparison.Ordinal);
        return sanitized.Length <= MaxLength ? sanitized : sanitized[..MaxLength];
    }
}

public interface IPgToolRunner
{
    Task<PgToolResult> RunAsync(PgToolInvocation invocation, CancellationToken cancellationToken = default);
}

/// <summary>
/// Pure, testable argument construction. Identifiers are derived from validated project
/// metadata and re-checked here before they reach a child process.
/// </summary>
public static partial class PgToolArguments
{
    private const string IdentifierPattern = "^[a-z][a-z0-9_]{0,62}$";

    [GeneratedRegex(IdentifierPattern)]
    private static partial Regex IdentifierRegex();

    public static IReadOnlyList<string> BuildDump(PgConnectionSettings connection, string database)
    {
        ValidateIdentifier(database, nameof(database));

        return
        [
            "--format=custom",
            "--host=" + connection.Host,
            "--port=" + connection.Port,
            "--username=" + connection.Username,
            "--dbname=" + database
        ];
    }

    public static IReadOnlyList<string> BuildRestore(PgConnectionSettings connection, string database)
    {
        ValidateIdentifier(database, nameof(database));

        return
        [
            "--dbname=" + database,
            "--host=" + connection.Host,
            "--port=" + connection.Port,
            "--username=" + connection.Username,
            "--clean",
            "--if-exists",
            "--single-transaction",
            "--exit-on-error",
            "--no-owner"
        ];
    }

    /// <summary>The role is sent through <c>PGOPTIONS</c>, so it must be a bare safe identifier.</summary>
    public static string BuildRoleOption(string ownerRole)
    {
        ValidateIdentifier(ownerRole, nameof(ownerRole));
        return "-c role=" + ownerRole;
    }

    private static void ValidateIdentifier(string value, string parameterName)
    {
        if (string.IsNullOrEmpty(value) || !IdentifierRegex().IsMatch(value))
        {
            throw new ArgumentException(
                $"Invalid PostgreSQL identifier for {parameterName}.",
                parameterName);
        }
    }
}
