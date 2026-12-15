namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class SharedTableReadBasisTests
{
    /// <summary>A raw-only read drain cannot qualify decoded ordinary positions or owner-stamp addresses.</summary>
    [Theory]
    [MemberData(nameof(Populations))]
    public async Task DrainAsync_LossyReadLocators_DoNotQualifyDecodedKeyConsumers(
        string target,
        bool required
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, required, false, true, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var guard = new MySqlGraphNativeProofGuard(frame);
        await guard.ProtectAsync(
            [
                new MySqlGraphHostDomainProtection.DomainRequest(
                    binding,
                    Assert.Single(binding.Descriptor.HostReadProofs),
                    GraphInstanceKey.Of(7L),
                    []),
            ],
            cancellationToken);

        var root = MySqlGraphSourceQuery.Root(context, source, GraphInstanceKey.Of(7L));
        var range = new MySqlGraphHostProofStore.Range(
            binding,
            source.Metadata,
            new Dictionary<IProperty, object?> { [source.Metadata.FindProperty(nameof(Detail.GraphId))!] = 7L });

        var component = new MySqlGraphHostProofStore.Component(
            range,
            source.Metadata.FindProperty(nameof(Detail.Cost))!,
            root);

        // Act
        await range.DrainAsync(frame, cancellationToken);

        // WHY: Record.Exception completes this stale-locator check while the captured frame remains owned.
        // ReSharper disable once AccessToDisposedClosure
        var ordinary = Record.Exception(() => MySqlGraphWriterSourceQuery.After(root, frame, source, null));
        var owner = await Record.ExceptionAsync(async () => await component.ReadCurrentAsync(frame, cancellationToken));
        await CompleteGuardAsync(frame, guard, cancellationToken);

        // Assert
        Assert.IsType<GraphQueryException>(ordinary);
        Assert.IsType<GraphQueryException>(owner);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
