namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Saves failure-only container evidence without replacing the original cleanup failures.</summary>
internal static class NativeCleanupDiagnostics
{
    internal const string DirectoryKey = "Doka.Graph.Testing.ContainerLogDirectory";

    /// <summary>Retains redacted stdout/stderr and reports capture errors after the original failures.</summary>
    internal static async Task<AggregateException> CaptureAsync(
        IReadOnlyList<Exception> failures,
        string directory,
        string password,
        Func<Task<(string Stdout, string Stderr)>> readLogs
    )
    {
        var errors = failures.ToList();
        var captured = false;

        try
        {
            Directory.CreateDirectory(directory);
            var logs = await readLogs();

            // WHY: Fixture credentials can appear in server diagnostics and must not enter retained artifacts.
            await File.WriteAllTextAsync(
                Path.Combine(directory, "stdout.log"),
                logs.Stdout.Replace(password, "[redacted]", StringComparison.Ordinal),
                CancellationToken.None);

            await File.WriteAllTextAsync(
                Path.Combine(directory, "stderr.log"),
                logs.Stderr.Replace(password, "[redacted]", StringComparison.Ordinal),
                CancellationToken.None);

            captured = true;
        }
        catch (Exception error)
        {
            // WHY: Failed evidence collection must remain visible without masking or reordering cleanup failures.
            errors.Add(error);
        }

        var message = captured
            ? "Native database cleanup failed. Container logs: " + directory
            : "Native database cleanup and container log capture failed. Diagnostic directory: " + directory;

        var failure = new AggregateException(message, errors);
        failure.Data[DirectoryKey] = directory;

        return failure;
    }
}
