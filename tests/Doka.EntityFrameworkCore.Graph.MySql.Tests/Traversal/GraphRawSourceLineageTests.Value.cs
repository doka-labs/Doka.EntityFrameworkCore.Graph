namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphRawSourceLineageTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>A page cannot lend raw authority after disposal or to a different genuine frame or source.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task Value_RawPageAndRelation_RejectForeignAndDisposedOwners(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, modelShape: "tph");
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(TphRawLineageGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 2048 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var scope = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            7L,
            MySqlGraphFeatureSource.RequiredSources(binding.Descriptor),
            null,
            cancellationToken);

        using var features = new MySqlGraphFeatureSource(scope);
        var source = binding.Descriptor.Sources.Single(value => value.Kind is GraphSourceKind.Edge);
        var otherSource = binding.Descriptor.Sources.Single(value => value.Kind is GraphSourceKind.Node);
        using var observation = database.Probe.Observe();
        using var current = features.Open(source);
        using var page = await current.ReadAsync(1, cancellationToken)
            ?? throw new InvalidOperationException("The genuine raw authority source row is missing.");

        await PrepareRelationAsync(features, page, cancellationToken);
        var native = page.NativePage;
        var relation = page.NativeRelation;
        var property = MySqlGraphSourceQuery
            .Locator(source)[0];

        var leased = native.ProviderOperand(0, property);

        // WHY: EF keeps models in a size-limited memory cache that this assembly's tests share and skips storing a
        // model when it is full, so the shared model is passed explicitly instead of through that cache.
        await using var otherContext = database.CreateContext(model: context.Model);
        await using var otherTransaction = await otherContext.Database.BeginTransactionAsync(cancellationToken);
        var otherBinding = GraphBinding.Create(otherContext, typeof(TphRawLineageGraph));
        var foreignBinding = GraphBinding.Create(context, typeof(RawLineageGraph));
        var otherExecution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 2048 },
            cancellationToken);

        var otherBoundary = new MySqlGraphMutationBoundary();
        await using var otherFrame = await MySqlGraphMutationScope.OpenAsync(
            otherBinding,
            otherExecution,
            otherBoundary,
            cancellationToken);

        using var dependent = MySqlGraphDirectQuery.Create(
            frame,
            binding.Descriptor,
            source,
            relation.Query,
            MySqlGraphSourceQuery.Locator(source),
            1,
            MySqlGraphNativeReadDependency.FromPoints(relation));

        // Act
        var initialCount = page.Count;
        var initialValue = page.Root.Value(page[0], source.Metadata.FindProperty(nameof(RawLineageEdge.Id))!);

        var ownConnection = frame.Lease.NativeConnection;
        var otherConnection = otherFrame.Lease.NativeConnection;

        // WHY: Record.Exception runs this callback synchronously before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var foreignFrame = Record.Exception(() => native.RequireCurrent(otherFrame, source));

        // WHY: Record.Exception runs this callback synchronously before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var foreignSource = Record.Exception(() => native.RequireCurrent(frame, otherSource));
        var foreignDependency = Record.Exception(() =>

            // WHY: Record.Exception runs this callback synchronously before the captured value is disposed.
            // ReSharper disable once AccessToDisposedClosure
            relation.RequireCurrent(otherFrame, otherBinding.Descriptor));

        var foreignDefinition = Record.Exception(() =>

            // WHY: Record.Exception runs this callback synchronously before the captured value is disposed.
            // ReSharper disable once AccessToDisposedClosure
            relation.RequireCurrent(frame, foreignBinding.Descriptor));

        // WHY: Release the dependent root before exercising its detached dependency under the original frame.
        // ReSharper disable once DisposeOnUsingVariable
        dependent.Dispose();
        dependent.RequireDependency();
        await otherFrame.CompleteAsync(cancellationToken);
        execution.Retain(1);
        object? retainedValue;
        Exception? releasedOperand;
        Exception? releasedPosition;
        Exception? releasedRelation;
        Exception? releasedDependency;

        try
        {
            var position = leased.Snapshot(frame);

            // WHY: The detached position must retain its witness when the source page no longer owns native values.
            // ReSharper disable once DisposeOnUsingVariable
            page.Dispose();
            position.RequireCurrent(frame);
            var retained = position.Parameter(property, "detached_position");
            await using var parameterCommand = frame.Lease.NativeConnection.CreateCommand();
            var bound = MySqlGraphCommand.BindNativeParameter(parameterCommand, retained);
            retainedValue = bound.Value;
            releasedOperand = Record.Exception(() => native.ProviderOperand(0, property));
            releasedPosition = Record.Exception(() => leased.Parameter(property, "disposed_position"));
            releasedRelation = Record.Exception(() => relation.Query);
            releasedDependency = Record.Exception(dependent.RequireDependency);
        }
        finally
        {
            execution.Release(1);
        }

        // WHY: Complete all source/feature ownership before observing the final native-frame retention ledger.
        // ReSharper disable once DisposeOnUsingVariable
        features.Dispose();

        // WHY: The scope is released before the final native-frame retention ledger is observed.
        // ReSharper disable once DisposeOnUsingVariable
        scope.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(1, initialCount);
        Assert.Equal(11L, Assert.IsType<long>(initialValue));
        Assert.NotSame(ownConnection, otherConnection);
        Assert.Same(binding.Descriptor, otherBinding.Descriptor);
        Assert.Same(binding.Descriptor.Workset.Model, foreignBinding.Descriptor.Workset.Model);
        Assert.NotSame(binding.Descriptor, foreignBinding.Descriptor);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(foreignFrame)
                .Reason);

        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(foreignSource)
                .Reason);

        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(foreignDependency)
                .Reason);

        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(foreignDefinition)
                .Reason);

        Assert.Equal(101L, Assert.IsType<long>(retainedValue));
        Assert.IsType<ObjectDisposedException>(releasedOperand);
        Assert.IsType<ObjectDisposedException>(releasedPosition);
        Assert.IsType<ObjectDisposedException>(releasedRelation);
        Assert.IsType<ObjectDisposedException>(releasedDependency);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0L, otherExecution.RetainedRecords);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }
}
