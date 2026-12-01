namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPhysicalParentInputTests
{
    /// <summary>Keeps the original complete native PK and rejects substituted parent, binding, frame and row.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ObservePhysicalParentRow_PhysicalParentInputs_KeepNativeKeysAndExactOwners(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var codec = new LocatorCodec();
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, codec),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(702L)
            .Binding;

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var parent = Parent(binding);
        var primary = parent.Metadata.FindPrimaryKey()!.Properties;
        var scope = parent.Metadata.FindProperty(nameof(NativeEdge.GraphId))!;
        using var observation = database.Probe.Observe();
        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            parent.Metadata,
            new Dictionary<IProperty, object?> { [scope] = 702L },
            cancellationToken);

        using var cursor = range.OpenCursor([]);
        using var page = await cursor.ReadAsync(1, cancellationToken)
            ?? throw new InvalidOperationException("The actual native parent row is absent.");

        Assert.Equal(10L, page.Value(0, primary[1]));
        var retained = execution.RetainedRecords;
        codec.Reset();

        // Act
        var inputs = MySqlGraphNativeReadDependency.ObservePhysicalParentRow(frame, binding, parent, page, 0);
        var dependency = inputs.Dependency;
        var copiedDependency = dependency;
        Assert.Equal(2, inputs.Count);
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        for (var index = 0; index < inputs.Count; index++)
        {
            var operand = inputs.Operand(index);
            Assert.Same(primary[index], operand.Property);
            var parameter = Assert.IsType<MySqlParameter>(
                MySqlGraphCommand.BindNativeParameter(
                    command,
                    operand.Parameter(primary[index], "parent" + index.ToString(CultureInfo.InvariantCulture))));

            Assert.Equal(
                index == 0
                    ? (object)702L
                    : 101UL,
                parameter.Value);

            if (index == 1)
            {
                Assert.Equal(MySqlDbType.UInt64, parameter.MySqlDbType);
                Assert.False(parameter.IsNullable);
                var facets = (parameter.MySqlDbType, parameter.Size, parameter.Precision, parameter.Scale);
                parameter.Value = 999UL;
                parameter.Size = 99;
                var replay = Assert.IsType<MySqlParameter>(
                    MySqlGraphCommand.BindNativeParameter(
                        command,
                        operand.Parameter(primary[index], "parentReplay")));

                Assert.Equal(101UL, replay.Value);
                Assert.Equal(facets, (replay.MySqlDbType, replay.Size, replay.Precision, replay.Scale));
            }
        }

        var substituted = new GraphSourceDescriptor(
            parent.Path,
            parent.Metadata,
            parent.Kind,
            parent.GraphOwned,
            parent.OwnerPath,
            parent.GraphKey,
            parent.Key,
            parent.SourceKey,
            parent.TargetKey,
            parent.EdgeKind,
            parent.Order,
            parent.Roles,
            parent.PrivateProofs,
            parent.CreationProperties);

        Assert.Throws<GraphMutationRejectedException>(() =>
            MySqlGraphNativeReadDependency.ObservePhysicalParentRow(frame, binding, substituted, page, 0));

        var anotherParent = binding.Descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(NativeNode));
        Assert.Throws<GraphMutationRejectedException>(() =>
            MySqlGraphNativeReadDependency.ObservePhysicalParentRow(frame, binding, anotherParent, page, 0));

        Assert.Throws<GraphMutationRejectedException>(() =>
            MySqlGraphNativeReadDependency.ObservePhysicalParentRow(frame, binding, parent, page, -1));

        Assert.Throws<GraphMutationRejectedException>(() =>
            MySqlGraphNativeReadDependency.ObservePhysicalParentRow(frame, binding, parent, page, page.Count));

        var anotherBinding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(702L)
            .Binding;

        Assert.Throws<InvalidOperationException>(() =>
            MySqlGraphNativeReadDependency.ObservePhysicalParentRow(frame, anotherBinding, parent, page, 0));

        await using (var foreignContext = database.CreateContext())
        await using (await foreignContext.Database.BeginTransactionAsync(cancellationToken))
        {
            var foreignBinding = foreignContext
                .Graph<NativeDirectedGraph>()
                .InGraph(702L)
                .Binding;

            var foreignExecution = new GraphExecutionScope(
                new GraphQueryOptions { MaxRetainedSearchStates = 256 },
                cancellationToken);

            var foreignBoundary = new MySqlGraphMutationBoundary();
            await using var foreignFrame = await MySqlGraphMutationScope.OpenAsync(
                foreignBinding,
                foreignExecution,
                foreignBoundary,
                cancellationToken);

            Assert.Throws<GraphMutationRejectedException>(() =>
                MySqlGraphNativeReadDependency.ObservePhysicalParentRow(
                    foreignFrame,
                    foreignBinding,
                    Parent(foreignBinding),
                    page,
                    0));

            await foreignFrame.CompleteAsync(cancellationToken);
            Assert.Equal(0L, foreignExecution.RetainedRecords);
        }

        dependency.RequireCurrent(frame, binding.Descriptor);
        copiedDependency.RequireCurrent();
        Assert.Equal(retained, execution.RetainedRecords);
        Assert.Equal(0, codec.Encoded);
        Assert.Equal(0, codec.Decoded);

        // WHY: Release page, cursor and range before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        page.Dispose();

        // WHY: The cursor is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        cursor.Dispose();

        // WHY: The range is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before Assert.Equal(0L, execution.RetainedRecords); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.True(boundary.GatesReleased);
        Assert.Same(host, context.Database.CurrentTransaction);
    }
}
