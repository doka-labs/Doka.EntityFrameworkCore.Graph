namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostAuxiliaryProofTests
{
    /// <summary>Freezes old and new owner coordinates before any native domain lookup or Host callback.</summary>
    [Theory]
    [MemberData(nameof(Scopes))]
    public async Task CaptureEntries_OriginalAndProposedAuxiliaryInputs_StayFrozenAfterTrackerValuesMove(
        string target,
        bool ownScope
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, ownScope, includeAuxiliary: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var window = new AuxiliaryWindow
        {
            Id = 101,
            GraphId = 7,
            EdgeId = 11,
        };

        context.Attach(window);
        window.GraphId = 8;
        window.EdgeId = 22;
        var binding = GraphBinding.Create(context, typeof(AuxiliaryGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        using var plan = GraphHostMutationPlan.Create(context, execution);

        // Act
        plan.CaptureEntries();
        window.GraphId = 9;
        window.EdgeId = 33;
        var original = plan.Domains.Single(domain => domain.IsOriginal);
        var proposed = plan.Domains.Single(domain => !domain.IsOriginal);

        // Assert
        Assert.Equal(
            ownScope
                ? 7L
                : 11L,
            Assert.Single(original.Components));

        Assert.Equal(
            ownScope
                ? 8L
                : 22L,
            Assert.Single(proposed.Components));

        Assert.Equal(!ownScope, original.Binding.RequiresOwnerResolution);
        Assert.Equal(!ownScope, proposed.Binding.RequiresOwnerResolution);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
