using System.Diagnostics;
using System.Text;
using DomiBase.Application.Backups;
using Microsoft.Extensions.Logging;

namespace DomiBase.Infrastructure.Backups;

/// <summary>
/// Runs <c>pg_dump</c>/<c>pg_restore</c> without a shell. In development the tools run inside
/// the PostgreSQL container via <c>docker exec -i</c> because they are not on the Windows PATH;
/// deployments can use the binaries directly. The password is supplied only as an environment
/// variable and is redacted from any diagnostic text.
/// </summary>
public sealed class PgToolRunner(BackupOptions options, ILogger<PgToolRunner> logger) : IPgToolRunner
{
    private const int MaxErrorLength = PgToolError.MaxLength;

    private static readonly string[] PgEnvironmentNames =
    [
        "PGPASSWORD",
        "PGOPTIONS",
        "PGCONNECT_TIMEOUT",
        "PGAPPNAME"
    ];

    public async Task<PgToolResult> RunAsync(
        PgToolInvocation invocation,
        CancellationToken cancellationToken = default)
    {
        var startInfo = new ProcessStartInfo
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = invocation.StandardInput is not null
        };

        if (options.ToolMode == BackupToolMode.Docker)
        {
            startInfo.FileName = "docker";
            startInfo.ArgumentList.Add("exec");
            if (invocation.StandardInput is not null)
            {
                startInfo.ArgumentList.Add("-i");
            }

            // docker exec does not inherit client environment variables; forward only the
            // names required by libpq. Values stay in the child process environment.
            foreach (var name in PgEnvironmentNames)
            {
                startInfo.ArgumentList.Add("-e");
                startInfo.ArgumentList.Add(name);
            }

            startInfo.ArgumentList.Add(options.DockerContainer!);
            startInfo.ArgumentList.Add(invocation.Program);
        }
        else
        {
            startInfo.FileName = invocation.Program;
        }

        foreach (var argument in invocation.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        startInfo.Environment["PGPASSWORD"] = invocation.Connection.Password;
        startInfo.Environment["PGOPTIONS"] = PgToolArguments.BuildRoleOption(invocation.OwnerRole);
        startInfo.Environment["PGCONNECT_TIMEOUT"] = "5";
        startInfo.Environment["PGAPPNAME"] = "domibase-backup";

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("The PostgreSQL backup tool could not be started.");

        var error = new StringBuilder();
        try
        {
            var inputTask = invocation.StandardInput is null
                ? Task.CompletedTask
                : CopyInputAsync(invocation.StandardInput, process, cancellationToken);
            var outputTask = process.StandardOutput.BaseStream.CopyToAsync(
                invocation.StandardOutput,
                cancellationToken);
            var errorTask = ReadErrorAsync(process, error, cancellationToken);

            await process.WaitForExitAsync(cancellationToken);
            await Task.WhenAll(inputTask, outputTask, errorTask);

            if (process.ExitCode != 0)
            {
                logger.LogWarning(
                    "PostgreSQL backup tool {Tool} exited with code {ExitCode}.",
                    invocation.Program,
                    process.ExitCode);
            }

            return new PgToolResult(
                process.ExitCode,
                PgToolError.Redact(error.ToString(), invocation.Connection.Password));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new PgToolResult(1, "The backup tool stopped unexpectedly.");
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            throw;
        }
        finally
        {
            invocation.StandardOutput.Flush();
        }
    }

    private static async Task CopyInputAsync(
        Stream input,
        Process process,
        CancellationToken cancellationToken)
    {
        await using (input)
        {
            await input.CopyToAsync(process.StandardInput.BaseStream, cancellationToken);
        }

        process.StandardInput.Close();
    }

    private static async Task ReadErrorAsync(Process process, StringBuilder error, CancellationToken cancellationToken)
    {
        var buffer = new char[1024];
        while (error.Length < MaxErrorLength)
        {
            var read = await process.StandardError.ReadAsync(buffer.AsMemory(), cancellationToken);
            if (read == 0)
            {
                break;
            }

            error.Append(buffer, 0, read);
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // Process already exited.
        }
    }

}
