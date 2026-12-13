namespace Doka.EntityFrameworkCore.Graph.Benchmarks.Tests;

/// <summary>Checks scaled native cost comparisons without performance thresholds.</summary>
public sealed class WeightedBenchmarksTests
{
    [Theory]
    [InlineData("chain", 4, 2)]
    [InlineData("irrelevant", 4, 2)]
    [InlineData("cycle", 4, (int)GraphSignedCostOutcome.NoFiniteMinimum)]
    [InlineData("hop-tie", 4, 2)]
    [InlineData("direct", 129, 1)]
    public async Task SetupReferenceAsync_AndPublicCandidate_PreserveTheScaledOracle(
        string domain,
        int size,
        int expected
    )
    {
        // Arrange
        var input = new WeightedBenchmarks.Scenario
        {
            Domain = domain,
            Size = size,
        };

        var reference = new WeightedBenchmarks
        {
            Engine = "sqlite-memory",
            Input = input,
        };

        var candidate = new WeightedBenchmarks
        {
            Engine = "sqlite-memory",
            Input = input,
        };

        try
        {
            await reference.SetupReferenceAsync();
            await candidate.SetupCandidateAsync();

            // Act
            var baseline = await reference.Reference();
            var actual = await candidate.Candidate();

            // Assert
            Assert.Equal(expected, baseline);
            Assert.Equal(baseline, actual);
        }
        finally
        {
            await candidate.CleanupAsync();
            await reference.CleanupAsync();
        }
    }

    [Theory]
    [InlineData("chain", 128)]
    [InlineData("cycle", 128)]
    [InlineData("irrelevant", 128)]
    [InlineData("hop-tie", 128)]
    [InlineData("direct", 1)]
    [InlineData("direct", 128)]
    [InlineData("direct", 129)]
    [InlineData("direct", 1024)]
    public void TypeToBenchmarks_ScaleCase_DeclaresReferenceAndCandidate(
        string domain,
        int size
    )
    {
        // Arrange
        using var discovery = BenchmarkConverter.TypeToBenchmarks(typeof(WeightedBenchmarks));
        var label = FormattableString.Invariant($"{domain}-{size}");

        // Act
        var methods = discovery
            .BenchmarksCases
            .Where(item => item.Parameters.Items.Any(parameter => parameter.Value.ToString() == label))
            .Select(item => item.Descriptor.WorkloadMethod.Name)
            .ToHashSet(StringComparer.Ordinal);

        // Assert
        Assert.True(methods.SetEquals(["Reference", "Candidate"]));
    }
}
