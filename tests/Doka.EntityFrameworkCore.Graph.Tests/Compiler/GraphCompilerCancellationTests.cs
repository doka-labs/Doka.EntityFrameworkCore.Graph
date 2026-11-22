namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks cancellation admission at the actual SDK compiler driver boundary.</summary>
public sealed class GraphCompilerCancellationTests
{
    /// <summary>A pre-canceled compile preserves its caller token before starting compiler work.</summary>
    [Fact]
    public async Task CompileAsync_PreCanceledCompilation_PreservesTheOriginalToken()
    {
        // Arrange
        using var compiler = new GraphCompilerDriver();
        using var cancellation = new CancellationTokenSource();
        var sources = new Dictionary<string, string> { ["Valid.cs"] = "public sealed class Valid { }" };
        await cancellation.CancelAsync();

        // Act
        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            compiler.CompileAsync(sources, null, null, cancellation.Token));

        // Assert
        Assert.Equal(cancellation.Token, failure.CancellationToken);
    }
}
