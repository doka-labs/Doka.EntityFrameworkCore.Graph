namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks retained cleanup evidence, credential redaction and original failure priority.</summary>
public sealed class NativeCleanupDiagnosticsTests
{
    /// <summary>Captures both log streams without changing the original failure identities or order.</summary>
    [Fact]
    public async Task CaptureAsync_Successful_CapturePreservesFailuresAndRedactsBothStreams()
    {
        // Arrange
        using var directory = new DiagnosticDirectory();
        var first = new IOException("Original context cleanup failed.");
        var second = new IOException("Original database cleanup failed.");
        const string password = "fixture-secret";
        var reads = 0;

        // Act
        var failure = await NativeCleanupDiagnostics.CaptureAsync(
            [first, second],
            directory.Path,
            password,
            () =>
            {
                reads++;

                return Task.FromResult(("stdout " + password, "stderr " + password));
            });

        var stdout = await File.ReadAllTextAsync(
            Path.Combine(directory.Path, "stdout.log"),
            TestContext.Current.CancellationToken);

        var stderr = await File.ReadAllTextAsync(
            Path.Combine(directory.Path, "stderr.log"),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(1, reads);
        Assert.Equal(new Exception[] { first, second }, failure.InnerExceptions);
        Assert.Equal(directory.Path, failure.Data[NativeCleanupDiagnostics.DirectoryKey]);
        Assert.Contains(directory.Path, failure.Message, StringComparison.Ordinal);
        Assert.Equal("stdout [redacted]", stdout);
        Assert.Equal("stderr [redacted]", stderr);
    }

    /// <summary>Failed Docker log reads remain secondary to the failure that requested the evidence.</summary>
    [Fact]
    public async Task CaptureAsync_LogReadFailure_RemainsAfterOriginalFailure()
    {
        // Arrange
        using var directory = new DiagnosticDirectory();
        var primary = new IOException("Database cleanup failed.");
        var capture = new IOException("Container log read failed.");

        // Act
        var failure = await NativeCleanupDiagnostics.CaptureAsync(
            [primary],
            directory.Path,
            "fixture-secret",
            () => Task.FromException<(string, string)>(capture));

        var retainedFiles = Directory.GetFiles(directory.Path);

        // Assert
        Assert.Equal(new Exception[] { primary, capture }, failure.InnerExceptions);
        Assert.Equal(directory.Path, failure.Data[NativeCleanupDiagnostics.DirectoryKey]);
        Assert.Contains("container log capture failed", failure.Message, StringComparison.Ordinal);
        Assert.Empty(retainedFiles);
    }

    /// <summary>Output failures remain visible and do not trigger another log-read attempt.</summary>
    [Fact]
    public async Task CaptureAsync_FileWriteFailure_PreservesPrimaryAndPartialEvidence()
    {
        // Arrange
        using var directory = new DiagnosticDirectory();
        Directory.CreateDirectory(Path.Combine(directory.Path, "stderr.log"));
        var primary = new IOException("Database cleanup failed.");
        var reads = 0;

        // Act
        var failure = await NativeCleanupDiagnostics.CaptureAsync(
            [primary],
            directory.Path,
            "fixture-secret",
            () =>
            {
                reads++;

                return Task.FromResult(("retained stdout", "stderr"));
            });

        var stdout = await File.ReadAllTextAsync(
            Path.Combine(directory.Path, "stdout.log"),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(1, reads);
        Assert.Equal(2, failure.InnerExceptions.Count);
        Assert.Same(primary, failure.InnerExceptions[0]);
        Assert.IsType<UnauthorizedAccessException>(failure.InnerExceptions[1], exactMatch: false);
        Assert.Equal("retained stdout", stdout);

        Assert.Contains("container log capture failed", failure.Message, StringComparison.Ordinal);
    }

    /// <summary>Owns only the unique filesystem tree used by one diagnostic control.</summary>
    private sealed class DiagnosticDirectory : IDisposable
    {
        internal DiagnosticDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "graph-cleanup-"
                + Guid
                    .NewGuid()
                    .ToString("N"));

            Directory.CreateDirectory(Path);
        }

        internal string Path { get; }

        /// <inheritdoc />
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
