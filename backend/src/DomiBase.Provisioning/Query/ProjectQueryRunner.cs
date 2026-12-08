using System.Data;
using System.Diagnostics;
using System.Text.Json;
using DomiBase.Application.Projects;
using DomiBase.Application.Query;
using Npgsql;

namespace DomiBase.Provisioning.Query;

/// <summary>
/// Runs an already validated admin SQL statement in the target project database. Opens a short
/// privileged connection, switches to the project owner and applies a statement timeout. Statements
/// that return rows (SELECT/WITH/RETURNING) are serialized as JSON-safe values with a row cap;
/// statements without a result set (DDL/INSERT/UPDATE/DELETE) return the affected row count.
/// </summary>
public sealed class ProjectQueryRunner(IProvisioningConnectionFactory connectionFactory)
    : IProjectQueryRunner
{
    private const int CommandTimeoutBufferSeconds = 5;

    public async Task<SqlQueryResult> RunAsync(
        ProjectResourceNames names,
        string statement,
        int maxRows,
        int timeoutMs,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await connectionFactory.OpenAsync(names.DatabaseName, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        var stopwatch = Stopwatch.StartNew();
        try
        {
            await ExecuteSettingAsync(
                connection,
                transaction,
                $"SET LOCAL ROLE {Q(names.OwnerRole)}",
                timeoutMs,
                cancellationToken);

            await using (var timeout = new NpgsqlCommand(
                "SELECT set_config('statement_timeout', @milliseconds, true)",
                connection,
                transaction))
            {
                timeout.Parameters.AddWithValue("milliseconds", timeoutMs.ToString());
                await timeout.ExecuteScalarAsync(cancellationToken);
            }

            await using var command = new NpgsqlCommand(statement, connection, transaction)
            {
                CommandTimeout = (timeoutMs / 1000) + CommandTimeoutBufferSeconds
            };

            var columns = new List<string>();
            var rows = new List<JsonElement>();
            var truncated = false;
            var affected = 0;
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                for (var index = 0; index < reader.FieldCount; index++)
                {
                    columns.Add(reader.GetName(index));
                }

                if (reader.FieldCount > 0)
                {
                    while (await reader.ReadAsync(cancellationToken))
                    {
                        if (rows.Count == maxRows)
                        {
                            truncated = true;
                            break;
                        }

                        rows.Add(ReadRow(reader));
                    }
                }
                else
                {
                    affected = reader.RecordsAffected;
                }
            }

            await transaction.CommitAsync(cancellationToken);
            stopwatch.Stop();

            var rowCount = columns.Count > 0 ? rows.Count : Math.Max(affected, 0);
            return new SqlQueryResult(columns, rows, rowCount, truncated, stopwatch.ElapsedMilliseconds);
        }
        catch (PostgresException exception)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw Translate(exception);
        }
        catch (NpgsqlException)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw new QueryExecutionException(
                "The database could not complete the query in the configured time.",
                ControlErrorCode.Conflict,
                "Reduce the statement complexity or raise the timeout.");
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    private static async Task ExecuteSettingAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string sql,
        int timeoutMs,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction)
        {
            CommandTimeout = (timeoutMs / 1000) + CommandTimeoutBufferSeconds
        };
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static JsonElement ReadRow(NpgsqlDataReader reader)
    {
        var values = new Dictionary<string, object?>(reader.FieldCount, StringComparer.Ordinal);
        for (var index = 0; index < reader.FieldCount; index++)
        {
            var name = reader.GetName(index);
            values[name] = reader.IsDBNull(index) ? null : NormalizeValue(reader.GetValue(index));
        }

        return JsonSerializer.SerializeToElement(values);
    }

    private static object? NormalizeValue(object value)
    {
        return value switch
        {
            DateTime dateTime => DateTime.SpecifyKind(dateTime, dateTime.Kind == DateTimeKind.Unspecified
                ? DateTimeKind.Utc
                : dateTime.Kind),
            DateTimeOffset dateTimeOffset => dateTimeOffset,
            byte[] bytes => Convert.ToBase64String(bytes),
            TimeSpan timeSpan => timeSpan.ToString(),
            _ => value
        };
    }

    private static QueryExecutionException Translate(PostgresException exception) => exception.SqlState switch
    {
        "42601" => new QueryExecutionException(
            "The SQL statement is not valid.",
            ControlErrorCode.Validation,
            RedactHint(exception)),
        "42P01" => new QueryExecutionException(
            "A table referenced by the query does not exist.",
            ControlErrorCode.Validation),
        "42703" => new QueryExecutionException(
            "A column referenced by the query does not exist.",
            ControlErrorCode.Validation),
        "42809" or "25006" => new QueryExecutionException(
            "Only read-only statements are allowed.",
            ControlErrorCode.Validation),
        "57014" => new QueryExecutionException(
            "The query timed out.",
            ControlErrorCode.Conflict,
            "Reduce the statement complexity or raise the timeout."),
        "42501" => new QueryExecutionException(
            "The query is not permitted for this project.",
            ControlErrorCode.Conflict),
        _ => new QueryExecutionException(
            "The database rejected the query.",
            ControlErrorCode.Conflict,
            RedactHint(exception))
    };

    private static string? RedactHint(PostgresException exception)
    {
        var detail = exception.MessageText;
        if (string.IsNullOrWhiteSpace(detail))
        {
            detail = exception.SqlState;
        }
        else if (!string.IsNullOrWhiteSpace(exception.SqlState))
        {
            detail = $"{detail} (SQLSTATE {exception.SqlState})";
        }

        if (exception.Position > 0)
        {
            detail += $", position {exception.Position}";
        }

        return detail.Length > 300 ? detail[..300] : detail;
    }

    private static string Q(string identifier) =>
        "\"" + identifier.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
}
