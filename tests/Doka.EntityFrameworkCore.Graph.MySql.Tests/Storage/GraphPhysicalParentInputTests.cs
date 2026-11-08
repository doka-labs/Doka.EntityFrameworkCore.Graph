namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises native physical parent inputs without acquiring logical source participation.</summary>
public sealed class GraphPhysicalParentInputTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphPhysicalParentInputTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets every original owner whose disposal must revoke a borrowed parent row.</summary>
    public static TheoryData<string, string> LifetimeCases
    {
        get
        {
            var result = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var owner in new[] { "page", "range", "frame" })
                {
                    result.Add(target.Alias, owner);
                }
            }

            return result;
        }
    }

    /// <summary>Keeps the original complete native PK and rejects substituted parent, binding, frame and row.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task PhysicalParentInputsKeepNativeKeysAndExactOwners(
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
        using var command = context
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
        await using (var foreignHost = await foreignContext.Database.BeginTransactionAsync(cancellationToken))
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
        page.Dispose();
        cursor.Dispose();
        range.Dispose();
        await frame.CompleteAsync(cancellationToken);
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

    /// <summary>Revokes copied dependencies and original operands when any genuine borrowed owner ends.</summary>
    [Theory]
    [MemberData(nameof(LifetimeCases))]
    public async Task PhysicalParentInputsEndWithTheirOriginalOwner(
        string target,
        string owner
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

        var inputs = MySqlGraphNativeReadDependency.ObservePhysicalParentRow(frame, binding, parent, page, 0);
        var dependency = inputs.Dependency;
        var copy = dependency;
        var operand = inputs.Operand(0);

        // Act
        switch (owner)
        {
            case "page":
                page.Dispose();

                break;
            case "range":
                range.Dispose();

                break;
            case "frame":
                await frame.DisposeAsync();

                break;
            default:
                throw new InvalidOperationException("The original borrowed owner is absent.");
        }

        Assert.ThrowsAny<InvalidOperationException>(() => inputs.RequireCurrent());
        Assert.ThrowsAny<InvalidOperationException>(() => copy.RequireCurrent());
        Assert.ThrowsAny<InvalidOperationException>(() => operand.Parameter(operand.Property, "revoked"));
        page.Dispose();
        cursor.Dispose();
        range.Dispose();

        if (owner != "frame")
        {
            await frame.CompleteAsync(cancellationToken);
            await frame.DisposeAsync();
        }

        // Assert
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.True(boundary.GatesReleased);
        Assert.Same(host, context.Database.CurrentTransaction);
    }

    private static GraphSourceDescriptor Parent(
        GraphBinding binding
    ) => binding.Descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(NativeEdge));

    private static void Configure(
        ModelBuilder model,
        LocatorCodec codec
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model
            .Entity<NativeEdge>()
            .HasKey(row => new
            {
                row.GraphId,
                row.StorageId,
            });

        model
            .Entity<NativeEdge>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever()
            .HasColumnType("bigint unsigned")
            .HasConversion(new ValueConverter<long, ulong>(value => codec.Encode(value), value => codec.Decode(value)));
    }

    private static async Task SeedAsync(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var seed = database.CreateContext();
        await seed.Database.ExecuteSqlRawAsync("INSERT INTO `NativeGraphs` (`Id`) VALUES (702)", cancellationToken);
        await seed.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `NativeNodes` (`StorageId`, `GraphId`, `Id`, `TenantId`, `Enabled`)
            VALUES (1, 702, 1, 0, 1), (2, 702, 2, 0, 1)
            """,
            cancellationToken);

        await seed.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `NativeEdges` (`GraphId`, `StorageId`, `FromId`, `ToId`, `TenantId`, `Enabled`)
            VALUES (702, 101, 1, 2, 0, 1)
            """,
            cancellationToken);
    }

    private sealed class LocatorCodec
    {
        internal int Encoded { get; private set; }
        internal int Decoded { get; private set; }

        internal ulong Encode(
            long value
        )
        {
            Encoded++;

            return checked((ulong)(value * 10));
        }

        internal long Decode(
            ulong value
        )
        {
            Decoded++;

            return checked((long)(value / 10));
        }

        internal void Reset()
        {
            Encoded = 0;
            Decoded = 0;
        }
    }
}
