namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderStructuralComparisonTests
{
    /// <summary>Checks duplicate/cyclic literal answers, original paths and native cleanup.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Comparison")]
    [MemberData(nameof(Cases))]
    public async Task CanReachAsync_NativeCandidates_PreservePublicAnswersAndActualWorkspaceOwnership(
        string target,
        bool installed,
        string strategy
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var comparison = installed
            ? await ArrangeAsync<PairInstalledContext>(resources, target, true, strategy, cancellationToken)
            : await ArrangeAsync<PairTemporaryContext>(resources, target, false, strategy, cancellationToken);

        // Act
        var observed = await CompareAsync(comparison, cancellationToken);
        _output.WriteLine(Report(comparison, observed));

        // Assert
        AssertComparison(comparison, observed);
    }
}
