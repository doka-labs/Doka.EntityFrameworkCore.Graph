namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeEndpointColumnDomainTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Cannot substitute another genuinely observed property for a required domain witness.</summary>
    [Theory]
    [MemberData(nameof(MissingDomains))]
    public async Task AcquireAsync_ReversedEndpointRelation_RequiresAllThreeActualObservedDomains(
        string target,
        string missing
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "varchar"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var definition = GraphBinding.Create(context, typeof(GraphPrivateProofEndpointDomainTests.StringGraph));
        var owner = definition.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Edge);
        var binding = GraphPrivateProofSchema.Bind(definition.Descriptor, owner);
        var from = owner.SourceKey!.Components.Single()
            .Property!.Metadata;

        var to = owner.TargetKey!.Components.Single()
            .Property!.Metadata;

        var (coordinate, use) = Coordinate(binding, owner.SourceKey);
        var other = Coordinate(binding, owner.TargetKey)
            .Coordinate;

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            definition,
            execution,
            boundary,
            cancellationToken);

        Exception? failure;
        using var observation = database.Probe.Observe();

        // Act
        using (var ownerRange = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            owner.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken))
        using (var privateRange = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            binding.Source.Metadata,
            new Dictionary<IProperty, object?> { [binding.Address[0]] = 7L },
            cancellationToken))
        using (var sourceColumns = await ReadSourceAsync(
            frame,
            definition,
            owner,
            ownerRange,
            [
                missing is "source"
                    ? from
                    : to,
            ],
            cancellationToken))
        using (var copiedColumns = await ReadSourceAsync(
            frame,
            definition,
            owner,
            ownerRange,
            [
                missing is "copied"
                    ? to
                    : from,
            ],
            cancellationToken))
        using (var privateColumns = await ReadPrivateAsync(
            frame,
            definition,
            binding,
            privateRange,
            [
                binding.Address[missing is "private"
                    ? other
                    : coordinate],
            ],
            cancellationToken))
        {
            failure = Record.Exception(() =>
            {
                using var relation = MySqlGraphNativeColumnFacts.Relation.ForReversedPrivateUse(

                    // WHY: Record.Exception completes this relation check inside all three observed-column ownership
                    // scopes.
                    // ReSharper disable once AccessToDisposedClosure
                    frame,
                    definition,
                    binding,
                    coordinate,
                    use,

                    // WHY: Record.Exception completes this relation check inside all three observed-column ownership
                    // scopes.
                    // ReSharper disable once AccessToDisposedClosure
                    sourceColumns,

                    // WHY: Record.Exception completes this relation check inside all three observed-column ownership
                    // scopes.
                    // ReSharper disable once AccessToDisposedClosure
                    copiedColumns,

                    // WHY: Record.Exception completes this relation check inside all three observed-column ownership
                    // scopes.
                    // ReSharper disable once AccessToDisposedClosure
                    privateColumns);
            });
        }

        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("An unobserved domain passed."),
            cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(3, database.Probe.Commands.Count(command => IsColumns(command.Sql)));
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.Contains("__doka_matches", StringComparison.Ordinal));

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Same(host, context.Database.CurrentTransaction);
    }
}
