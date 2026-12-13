namespace Doka.EntityFrameworkCore.Graph.Benchmarks.Tests;

/// <summary>Exercises the actual forced-revisit benchmark on an isolated SQLite database.</summary>
public sealed class JourneyBenchmarkTests
{
    /// <summary>Checks measured optima against known results, including the forced self-loop pair.</summary>
    [Theory(Explicit = true)]
    [InlineData("constant", false, 60L)]
    [InlineData("waiting", false, 90L)]
    [InlineData("affine", true, 100L)]
    [InlineData("nonfifo", true, 20L)]
    [InlineData("revisit-fixed", false, 100L)]
    [InlineData("revisit-1", true, 100L)]
    [InlineData("revisit-128", false, 100L)]
    [InlineData("revisit-129", true, 100L)]
    [InlineData("revisit-1024", false, 100L)]
    public async Task Execute_StoredDurationWorkloads_ReferenceAndCandidateAgreeWithExpectedOptimum(
        string profile,
        bool fastest,
        long ticks
    )
    {
        // Arrange
        var baseline = new JourneyBenchmarks
        {
            Engine = "sqlite-memory",
            Profile = profile,
            Fastest = fastest,
        };

        var candidate = new JourneyBenchmarks
        {
            Engine = "sqlite-memory",
            Profile = profile,
            Fastest = fastest,
        };

        var expected = fastest
            ? ticks
            : GraphBenchmarkModel.Epoch.Ticks + ticks;

        try
        {
            await baseline.SetupReferenceAsync();
            await candidate.SetupCandidateAsync();

            // Act
            var reference = await baseline.Reference();
            var actual = await candidate.Candidate();

            // Assert
            Assert.Equal(expected, reference);
            Assert.Equal(expected, actual);
        }
        finally
        {
            try
            {
                await candidate.CleanupAsync();
            }
            finally
            {
                await baseline.CleanupAsync();
            }
        }
    }
}
