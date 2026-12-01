namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphObservedRelationTests
{
    /// <summary>Counts native CI aliases separately and transports the original converted fields unchanged.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task InspectAsync_NativeCiCanonicalCounts_KeepBinaryPhysicalRowsAndExactCodecInputs(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model =>
            {
                model
                    .HasCharSet("utf8mb4")
                    .UseCollation("utf8mb4_unicode_ci");

                var nodes = model
                    .Entity<ObservedCodecNode>()
                    .ToTable("ObservedCodecNodes")
                    .UseStorageEngine("InnoDB");

                nodes.HasKey(row => row.Physical);
                nodes
                    .Property(row => row.Physical)
                    .HasMaxLength(32)
                    .UseCollation("utf8mb4_bin");

                nodes
                    .Property(row => row.Canonical)
                    .HasConversion(
                        value => "native:" + value.Value,
                        value => new NativeCode(value.Substring(7)))
                    .HasMaxLength(64)
                    .UseCollation("utf8mb4_unicode_ci");

                nodes.HasAlternateKey(row => row.AltA);
                nodes.HasAlternateKey(row => row.AltB);
                var edges = model
                    .Entity<ObservedCodecEdge>()
                    .ToTable("ObservedCodecEdges")
                    .UseStorageEngine("InnoDB");

                edges.HasKey(row => row.Id);
                edges
                    .Property(row => row.Id)
                    .ValueGeneratedNever();

                edges
                    .HasOne(row => row.From)
                    .WithMany()
                    .HasPrincipalKey(row => row.AltA)
                    .HasForeignKey(row => row.Endpoint)
                    .OnDelete(DeleteBehavior.Restrict);

                edges
                    .HasOne(row => row.To)
                    .WithMany()
                    .HasPrincipalKey(row => row.AltB)
                    .HasForeignKey(row => row.Endpoint)
                    .OnDelete(DeleteBehavior.Restrict);

                model.HasGraph<ObservedCodecGraph>(graph =>
                {
                    graph
                        .IsUndirected()
                        .FixedInstance(7L);

                    graph.HostNodes<ObservedCodecNode>(node => node
                        .HasNodeKey(row => row.Canonical)
                        .WhereSource(row => row.Physical == "first"));

                    graph.Edges<ObservedCodecEdge>(edge => edge
                        .HasSourceReference(row => row.From)
                        .HasTargetReference(row => row.To)
                        .PrivateProofs(proof => proof
                            .Version()
                            .ToTable("ObservedCodecProofs")));
                });
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `ObservedCodecNodes` (`Physical`,`Canonical`,`AltA`,`AltB`)
            VALUES ('first','native:alpha',10,11),('FIRST','native:ALPHA',20,10)
            """,
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `ObservedCodecEdges` (`Id`,`Endpoint`) VALUES (1,10)",
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(ObservedCodecGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var edge = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Edge);
        var proof = GraphPrivateProofSchema.Bind(binding.Descriptor, edge);
        using var observation = database.Probe.Observe();
        List<string> raw = [];
        long[] counts;
        int pageCount;
        List<long> doubledCounts = [];
        List<(string Sql, string Address)> commands = [];
        GraphSourceKind? observedKind;
        int admittedCount;

        // Act
        using (var scope = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            7L,
            GraphPrivateProofSchema.RequiredSources(binding.Descriptor),
            null,
            cancellationToken,
            [proof]))
        using (var features = new MySqlGraphFeatureSource(scope))
        using (var owners = features.Open(edge))
        using (var owner = await owners.ReadAsync(1, cancellationToken)
            ?? throw new InvalidOperationException("The codec fixture has no actual native owner."))
        {
            await using var populations = new MySqlGraphObservedRelations(scope);
            var relation = await populations.GetAsync(
                scope.CanonicalPrincipal(edge, edge.SourceKey!),
                cancellationToken);

            observedKind = relation.Layout.Source.Kind;

            using (var admitted = features.Open(relation.Layout.Source))
            using (var admittedPage = await admitted.ReadAsync(2, cancellationToken))
            {
                admittedCount = admittedPage?.Count ?? 0;
            }

            await owner.EnsureNativeRelationAsync(cancellationToken);
            using var inputs = MySqlGraphObservedRelation.ObservedQueryInputs.FromOwner(
                frame,
                binding,
                owner.NativeRelation,
                [relation]);

            var root = relation.Query;
            var row = Expression.Parameter(root.ElementType, "observedCodecCarrier");
            var canonical = relation.Layout.Fields.Single(field => field.Origin.Name == "Canonical");
            var physical = relation.Layout.Fields.Single(field => field.Origin.Name == "Physical");

            counts =
            [
                await CountAsync(canonical, new NativeCode("alpha"), operationCancellationToken: cancellationToken),
                await CountAsync(canonical, new NativeCode("ALPHA"), operationCancellationToken: cancellationToken),
                await CountAsync(canonical, new NativeCode("missing"), operationCancellationToken: cancellationToken),
                await CountAsync(
                    canonical,
                    new NativeCode("native:alpha"),
                    operationCancellationToken: cancellationToken),
                await CountAsync(physical, "first", operationCancellationToken: cancellationToken),
                await CountAsync(physical, "FIRST", operationCancellationToken: cancellationToken),
                await CountAsync(physical, "First", operationCancellationToken: cancellationToken),
            ];

            var actualOwners = features.PageQuery(owner);
            var actualOwner = Expression.Parameter(actualOwners.ElementType, "observedCodecOwner");
            var sameCanonical = Expression.Equal(
                GraphRelationalProjection.Property(row, canonical.Carrier),
                GraphRelationalProjection.Parameter(new NativeCode("alpha"), typeof(NativeCode)));

            var participation = Expression.Lambda(
                MySqlGraphSourceQuery.Any(
                    actualOwners,
                    Expression.Lambda(sameCanonical, actualOwner)),
                row);

            using (var cursor = MySqlGraphObservedCursor.Open(
                relation,
                inputs,
                [canonical.Origin],
                participation,
                [actualOwners]))
            using (var page = await cursor.ReadAsync(2, cancellationToken))
            {
                pageCount = page?.Count ?? 0;

                for (var ordinal = 0; ordinal < pageCount; ordinal++)
                {
                    await using var command = context
                        .Database
                        .GetDbConnection()
                        .CreateCommand();

                    var parameter = MySqlGraphCommand.BindNativeParameter(
                        command,
                        page!
                            .ProviderOperand(ordinal, canonical.Origin)
                            .Parameter(canonical.Origin, "originalCodec"));

                    raw.Add((string)parameter.Value!);
                }
            }

            async ValueTask<long> CountAsync(
                GraphWorksetDescriptor.AddressField field,
                object operand,
                CancellationToken operationCancellationToken
            )
            {
                // WHY: Every local observation call is awaited inside the scopes owning these captured inputs and
                // readers.
                // ReSharper disable once AccessToDisposedClosure
                await inputs.ObserveAsync(operationCancellationToken);
                var equal = Expression.Equal(
                    GraphRelationalProjection.Property(row, field.Carrier),
                    GraphRelationalProjection.Parameter(operand, field.Carrier.ClrType));

                var selected = MySqlGraphSourceQuery.Where(root, Expression.Lambda(equal, row));
                var count = Expression.Call(
                    typeof(Queryable),
                    nameof(Queryable.LongCount),
                    [selected.ElementType],
                    selected.Expression);

                // WHY: Every local observation call is awaited inside the scopes owning these captured inputs and
                // readers.
                // ReSharper disable once AccessToDisposedClosure
                var ownerRoot = features.PageQuery(

                    // WHY: The owner input is read by the awaited observation call inside its owning scope.
                    // ReSharper disable once AccessToDisposedClosure
                    owner);

                var ownerRow = Expression.Parameter(ownerRoot.ElementType, "observedCodecCountOwner");
                var query = MySqlGraphObservedQueryPlan.Select<long>(
                    ownerRoot,
                    ownerRow,
                    Expression.Add(count, count),

                    // WHY: Every local observation call is awaited inside the scopes owning these captured inputs and
                    // readers.
                    // ReSharper disable once AccessToDisposedClosure
                    owner.NativeRelation.Ordinal(ownerRow),

                    // WHY: Every local observation call is awaited inside the scopes owning these captured inputs and
                    // readers.
                    // ReSharper disable once AccessToDisposedClosure
                    inputs);

                await using (var command = query.CreateDbCommand())
                {
                    // WHY: Every local observation call is awaited inside the scopes owning these captured inputs and
                    // readers.
                    // ReSharper disable once AccessToDisposedClosure
                    if (!context.Database.IsMariaDb())
                    {
                        commands.Add((command.CommandText, relation.Domains.Table.Address));
                        _output.WriteLine(command.CommandText);
                    }
                }

                // WHY: Every local observation call is awaited inside the scopes owning these captured inputs and
                // readers.
                // ReSharper disable once AccessToDisposedClosure
                using var loan = frame.BeginNativeScalarObservation(operationCancellationToken);
                using var answer = await MySqlGraphRows<long>.ReadDependencyAsync(
                    query,
                    execution,
                    1,

                    // WHY: Every local observation call is awaited inside the scopes owning these captured inputs and
                    // readers.
                    // ReSharper disable once AccessToDisposedClosure
                    dependency: MySqlGraphNativeReadDependency.FromObservedInputs(inputs),
                    actualObservation: loan,
                    cancellationToken: operationCancellationToken);

                var result = answer!.Rows.Single();
                doubledCounts.Add(result);

                return result / 2;
            }
        }

        // Assert
        Assert.Equal(
            new long[]
            {
                2,
                2,
                0,
                0,
                1,
                1,
                0,
            },
            counts);

        Assert.Equal(GraphSourceKind.HostNode, observedKind);
        Assert.Equal(1, admittedCount);
        Assert.Equal(2, pageCount);
        Assert.All(doubledCounts, count => Assert.Equal(0L, count % 2));

        // WHY: Assert every recorded command against its paired address in recorded order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var commandIndex = 0; commandIndex < commands.Count; commandIndex++)
        {
            var (sql, address) = commands[commandIndex];
            Assert.Equal(
                1,
                sql.Split(address)
                    .Length
                - 1);

            Assert.DoesNotContain("observedSeed", sql, StringComparison.Ordinal);
        }

        Assert.Equal(s_expectedStringNativeAlphaNativeAlpha, raw.Order(StringComparer.Ordinal));
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }
}
