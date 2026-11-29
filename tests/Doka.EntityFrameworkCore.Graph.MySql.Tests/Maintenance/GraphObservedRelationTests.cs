namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises real observed populations, scoped native counts and revoked borrowed dependencies.</summary>
public sealed class GraphObservedRelationTests
{
    private static readonly string[] s_expectedStringNativeAlphaNativeAlpha = ["native:ALPHA", "native:alpha"];
    private readonly ITestOutputHelper _output;
    private readonly GraphDatabaseFixture _servers;

    public GraphObservedRelationTests(
        GraphDatabaseFixture servers,
        ITestOutputHelper output
    )
    {
        _servers = servers;
        _output = output;
    }

    /// <summary>Pairs each server with ordinary, excluded, empty and repeated-canonical populations.</summary>
    public static TheoryData<string, string, bool> Cases
    {
        get
        {
            var result = new TheoryData<string, string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var scenario in new[]
                    {
                        "ordinary",
                        "graph-filtered",
                        "host-filtered",
                        "empty",
                        "aliases",
                    })
                {
                    result.Add(target.Alias, scenario, false);
                    result.Add(target.Alias, scenario, true);
                }
            }

            return result;
        }
    }

    /// <summary>Preserves actual Host admission, page splits and 0/1/many while borrowing one native owner.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task InspectAsync_PublishedCanonicalPopulation_KeepsExactPhysicalMultiplicity(
        string target,
        string scenario,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model =>
            {
                GraphPrivateProofSharedCoordinateTests.ConfigureObservedFixture(model, scenario == "aliases");
                model
                    .Entity<GraphPrivateProofSharedCoordinateTests.SharedProofNode>()
                    .Property<int>("Sequence")
                    .HasDefaultValue(-17);

                model.HasGraph<GraphPrivateProofSharedCoordinateTests.SharedProofGraph>(graph =>
                    graph.Nodes<GraphPrivateProofSharedCoordinateTests.SharedProofNode>(node =>
                        node.HasVersion<int>("Sequence")));

                if (installed)
                {
                    model.HasGraph<GraphPrivateProofSharedCoordinateTests.SharedProofGraph>(graph =>
                        graph.UseInstalledWorksets("ObservedWork"));
                }

                if (scenario is "host-filtered")
                {
                    model
                        .Entity<GraphPrivateProofSharedCoordinateTests.SharedProofNode>()
                        .HasQueryFilter(row => row.Id != 2);
                }
                else if (scenario is "empty")
                {
                    model
                        .Entity<GraphPrivateProofSharedCoordinateTests.SharedProofNode>()
                        .HasQueryFilter(row => row.Id < 0);
                }
                else if (scenario is "graph-filtered")
                {
                    model.HasGraph<GraphPrivateProofSharedCoordinateTests.SharedProofGraph>(graph =>
                        graph.Nodes<GraphPrivateProofSharedCoordinateTests.SharedProofNode>(node =>
                            node.WhereSource(row => row.Id != 2)));
                }
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);

        for (var index = 1; index <= 70; index++)
        {
            await context.Database.ExecuteSqlRawAsync(
                """INSERT INTO `SharedProofNodes` (`Id`,`AltA`,`AltB`) VALUES ({0},{1},{2})""",
                [
                    scenario == "aliases" && index == 2
                        ? 1
                        : index,
                    index * 10, index == 2
                        ? 10
                        : index * 10 + 1,
                ],
                cancellationToken);
        }

        await GraphPrivateProofSharedCoordinateTests.InsertObservedEdgeAsync(
            context,
            (1, 10, 11),
            (scenario == "aliases"
                ? 1
                : 2, 20, 10),
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(GraphPrivateProofSharedCoordinateTests.SharedProofGraph));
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
        var privateBinding = GraphPrivateProofSchema.Bind(binding.Descriptor, edge);
        long observed;
        long total;
        long claims;
        int scratchCreates;
        using var observation = database.Probe.Observe();

        // Act
        using (var scope = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            7L,
            GraphPrivateProofSchema.RequiredSources(binding.Descriptor),
            null,
            cancellationToken,
            [privateBinding]))
        using (var features = new MySqlGraphFeatureSource(scope))
        using (var owners = features.Open(edge))
        using (var owner = await owners.ReadAsync(1, cancellationToken)
            ?? throw new InvalidOperationException("The actual native owner page is absent."))
        {
            await using var populations = new MySqlGraphObservedRelations(scope);
            var purpose = scope.CanonicalPrincipal(edge, edge.SourceKey!);
            var relation = await populations.GetAsync(purpose, cancellationToken);
            Assert.Same(relation, await populations.GetAsync(purpose, cancellationToken));

            try
            {
                observed = relation.Count;
                await owner.EnsureNativeRelationAsync(cancellationToken);
                using var inputs = MySqlGraphObservedRelation.ObservedQueryInputs.FromOwner(
                    frame,
                    binding,
                    owner.NativeRelation,
                    [relation]);

                var root = relation.Query;
                var field = relation.Layout.Fields.Single(item => item.Origin.Name == "Id");
                var principal = Expression.Parameter(root.ElementType, "observedPrincipal");
                var predicate = Expression.Equal(
                    GraphRelationalProjection.Property(principal, field.Carrier),
                    GraphRelationalProjection.Parameter(1, typeof(int)));

                var selected = MySqlGraphSourceQuery.Where(root, Expression.Lambda(predicate, principal));
                total = await CountAsync(root, operationCancellationToken: cancellationToken);
                claims = await CountAsync(selected, operationCancellationToken: cancellationToken);
                var repeatedCount = Expression.Call(
                    typeof(Queryable),
                    nameof(Queryable.LongCount),
                    [selected.ElementType],
                    selected.Expression);

                var repeatRoot = features.PageQuery(owner);
                var repeatRow = Expression.Parameter(repeatRoot.ElementType, "repeatedObservedOwner");
                var repeated = MySqlGraphObservedQueryPlan.Select<long>(
                    repeatRoot,
                    repeatRow,
                    Expression.Add(repeatedCount, repeatedCount),
                    owner.NativeRelation.Ordinal(repeatRow),
                    inputs);

                await using (var native = repeated.CreateDbCommand())
                {
                    if (observed != 0
                        && !context.Database.IsMariaDb())
                    {
                        Assert.Equal(
                            1,
                            native.CommandText.Split(relation.Domains.Table.Address)
                                .Length
                            - 1);
                    }
                }

                using (var loan = frame.BeginNativeScalarObservation(cancellationToken))
                using (var answer = await MySqlGraphRows<long>.ReadDependencyAsync(
                    repeated,
                    execution,
                    1,
                    dependency: MySqlGraphNativeReadDependency.FromObservedInputs(inputs),
                    actualObservation: loan,
                    cancellationToken: cancellationToken))
                {
                    Assert.Equal(claims * 2, Assert.Single(answer!.Rows));
                }

                var targetRelation = await populations.GetAsync(
                    scope.CanonicalPrincipal(edge, edge.TargetKey!),
                    cancellationToken);

                var agreement = MySqlGraphPrivateProofAddressAgreement.CreateObserved(
                    binding.Descriptor,
                    edge,
                    privateBinding,
                    7L,
                    (dependent, endpoint) =>
                    {
                        Assert.Same(edge, dependent);

                        return true switch
                        {
                            _ when ReferenceEquals(endpoint, edge.SourceKey) => relation,
                            _ when ReferenceEquals(endpoint, edge.TargetKey) => targetRelation,
                            _ => throw new InvalidOperationException(
                                "The observed address selected another endpoint."),
                        };
                    });

                using (var agreementInputs = MySqlGraphObservedRelation.ObservedQueryInputs.FromOwner(
                    frame,
                    binding,
                    owner.NativeRelation,
                    [relation, targetRelation]))
                {
                    Assert.True(await BranchAsync(agreement.Forward, operationCancellationToken: cancellationToken));
                    Assert.False(
                        await BranchAsync(
                            agreement.Reverse!.Value,
                            operationCancellationToken: cancellationToken));

                    async ValueTask<bool> BranchAsync(
                        int branch,
                        CancellationToken operationCancellationToken
                    )
                    {
                        // WHY: Every local observation call is awaited inside the scopes owning these captured inputs
                        // and readers.
                        // ReSharper disable once AccessToDisposedClosure
                        await agreementInputs.ObserveAsync(operationCancellationToken);

                        // WHY: Every local observation call is awaited inside the scopes owning these captured inputs
                        // and readers.
                        // ReSharper disable once AccessToDisposedClosure
                        var ownersRoot = features.PageQuery(

                            // ReSharper disable once AccessToDisposedClosure
                            owner);

                        var query = MySqlGraphObservedQueryPlan.Select<bool>(
                            ownersRoot,
                            agreement.Row,
                            agreement.Reads[branch],

                            // WHY: Every local observation call is awaited inside the scopes owning these captured
                            // inputs and readers.
                            // ReSharper disable once AccessToDisposedClosure
                            owner.NativeRelation.Ordinal(agreement.Row),

                            // WHY: Every local observation call is awaited inside the scopes owning these captured
                            // inputs and readers.
                            // ReSharper disable once AccessToDisposedClosure
                            agreementInputs);

                        // WHY: Every local observation call is awaited inside the scopes owning these captured inputs
                        // and readers.
                        // ReSharper disable once AccessToDisposedClosure
                        if (!context.Database.IsMariaDb())
                        {
                            _output.WriteLine(
                                "Observed agreement branch "
                                + branch.ToString(CultureInfo.InvariantCulture));

                            _output.WriteLine(query.ToQueryString());
                        }

                        bool valid;

                        // WHY: Every local observation call is awaited inside the scopes owning these captured inputs
                        // and readers.
                        // ReSharper disable once AccessToDisposedClosure
                        using (var loan = frame.BeginNativeScalarObservation(operationCancellationToken))
                        using (var answer = await MySqlGraphRows<bool>.ReadDependencyAsync(
                            query,
                            execution,
                            1,

                            // WHY: Every local observation call is awaited inside the scopes owning these captured
                            // inputs and readers.
                            // ReSharper disable once AccessToDisposedClosure
                            dependency: MySqlGraphNativeReadDependency.FromObservedInputs(agreementInputs),
                            actualObservation: loan,
                            cancellationToken: operationCancellationToken))
                        {
                            valid = Assert.Single(answer!.Rows);
                        }

                        // WHY: Every local observation call is awaited inside the scopes owning these captured inputs
                        // and readers.
                        // ReSharper disable once AccessToDisposedClosure
                        await agreementInputs.ObserveAsync(operationCancellationToken);

                        return valid;
                    }
                }

                var sourceCoordinate = privateBinding
                    .Origins
                    .Select((item, index) => (item, index))
                    .Single(item => item
                        .item
                        .Uses
                        .OfType<GraphPrivateProofSchema.ForeignKeyOrigin>()
                        .Any(use => ReferenceEquals(use.Key, edge.SourceKey)));

                var sourceUse = sourceCoordinate
                    .item
                    .Uses
                    .Select((item, index) => (item, index))
                    .Single(item => item.item is GraphPrivateProofSchema.ForeignKeyOrigin foreign
                        && ReferenceEquals(foreign.Key, edge.SourceKey))
                    .index;

                using (var principalRead = await MySqlGraphPrivateProofPrincipalRead.OpenObservedAsync(
                    scope,
                    features,
                    privateBinding,
                    owner,
                    0,
                    sourceCoordinate.index,
                    sourceUse,
                    true,
                    (dependent, endpoint) =>
                    {
                        Assert.Same(edge, dependent);

                        return ReferenceEquals(endpoint, edge.SourceKey)
                            ? relation
                            : targetRelation;
                    },
                    cancellationToken))
                {
                    var expectedPrincipal = scenario switch
                    {
                        "empty" or "host-filtered" => 0,
                        "aliases" => 2,
                        _ => 1,
                    };

                    Assert.Equal(expectedPrincipal, principalRead.Count);

                    if (expectedPrincipal == 1)
                    {
                        var fieldProperty = relation.Layout.Fields.Single(item => item.Origin.Name == "AltA")
                            .Origin;

                        var nativePrincipal = principalRead.Operand();
                        Assert.Same(fieldProperty, nativePrincipal.Property);
                        await using var command = context
                            .Database
                            .GetDbConnection()
                            .CreateCommand();

                        var parameter = MySqlGraphCommand.BindNativeParameter(
                            command,
                            nativePrincipal.Parameter(fieldProperty, "nativePrincipal"));

                        Assert.Equal(20L, Convert.ToInt64(parameter.Value, CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        Assert.Throws<GraphMutationRejectedException>(principalRead.Operand);
                    }
                }

                async ValueTask<long> CountAsync(
                    IQueryable population,
                    CancellationToken operationCancellationToken
                )
                {
                    // WHY: Every local observation call is awaited inside the scopes owning these captured inputs and
                    // readers.
                    // ReSharper disable once AccessToDisposedClosure
                    await inputs.ObserveAsync(operationCancellationToken);
                    var count = Expression.Call(
                        typeof(Queryable),
                        nameof(Queryable.LongCount),
                        [population.ElementType],
                        population.Expression);

                    // WHY: Every local observation call is awaited inside the scopes owning these captured inputs and
                    // readers.
                    // ReSharper disable once AccessToDisposedClosure
                    var query = features.PageQuery(

                        // ReSharper disable once AccessToDisposedClosure
                        owner);

                    var row = Expression.Parameter(query.ElementType, "observedOwner");
                    var projected = MySqlGraphSourceQuery.Select<long>(query, Expression.Lambda(count, row));
                    long value;

                    // WHY: Every local observation call is awaited inside the scopes owning these captured inputs and
                    // readers.
                    // ReSharper disable once AccessToDisposedClosure
                    using (var loan = frame.BeginNativeScalarObservation(operationCancellationToken))
                    using (var answer = await MySqlGraphRows<long>.ReadDependencyAsync(
                        projected,
                        execution,
                        1,

                        // WHY: Every local observation call is awaited inside the scopes owning these captured inputs
                        // and readers.
                        // ReSharper disable once AccessToDisposedClosure
                        dependency: MySqlGraphNativeReadDependency.FromObservedInputs(inputs),
                        actualObservation: loan,
                        cancellationToken: operationCancellationToken))
                    {
                        value = Assert.Single(answer!.Rows);
                    }

                    // WHY: Every local observation call is awaited inside the scopes owning these captured inputs and
                    // readers.
                    // ReSharper disable once AccessToDisposedClosure
                    await inputs.ObserveAsync(operationCancellationToken);

                    return value;
                }

                MySqlGraphPhysicalSource.ProviderOperand? detached = null;

                using (var stageInputs = MySqlGraphObservedRelation.ObservedQueryInputs.FromRelation(relation))
                using (var cursor = MySqlGraphObservedCursor.Open(
                    relation,
                    stageInputs,
                    relation
                        .Layout
                        .Fields
                        .Select(item => item.Origin)
                        .ToArray()))
                {
                    var rawCount = 0L;

                    while (true)
                    {
                        using var page = await cursor.ReadAsync(7, cancellationToken);

                        if (page is null)
                        {
                            break;
                        }

                        rawCount += page.Count;

                        for (var ordinal = 0; ordinal < page.Count; ordinal++)
                        {
                            var original = relation.Layout.Fields[relation.Layout.PrimaryKey[0]].Origin;
                            var operand = page.ProviderOperand(ordinal, original);
                            detached ??= operand.Snapshot(frame);
                            Assert.Same(original, operand.Property);
                            Assert.False(operand.IsNull(frame));
                            await using var command = context
                                .Database
                                .GetDbConnection()
                                .CreateCommand();

                            var parameter = MySqlGraphCommand.BindNativeParameter(
                                command,
                                operand.Parameter(original, "observedOriginal"));

                            var sequence = page.NativePage.StageSequence(ordinal);
                            var expectedKey = true switch
                            {
                                _ when scenario is "aliases" => sequence * 10,
                                _ when scenario is "host-filtered" && sequence >= 2 => sequence + 1,
                                _ => sequence,
                            };

                            Assert.Equal(expectedKey, Convert.ToInt64(parameter.Value, CultureInfo.InvariantCulture));
                            var business = relation.Layout.Fields.Single(item => item.Origin.Name == "Sequence")
                                .Origin;

                            var businessParameter = MySqlGraphCommand.BindNativeParameter(
                                command,
                                page
                                    .ProviderOperand(ordinal, business)
                                    .Parameter(business, "businessSequence"));

                            Assert.Equal(-17L, Convert.ToInt64(businessParameter.Value, CultureInfo.InvariantCulture));
                        }
                    }

                    Assert.Equal(observed, rawCount);

                    // WHY: Close the observed cursor before validating that the detached ownership witness remains
                    // usable.
                    // ReSharper disable once DisposeOnUsingVariable
                    cursor.Dispose();
                    detached?.RequireCurrent(frame);
                }

                if (detached is not null)
                {
                    Assert.Throws<ObjectDisposedException>(() => detached.RequireCurrent(frame));
                }

                var carrier = (IEntityType)relation.Layout.Fields[0].Carrier.DeclaringType;
                var filteredRow = Expression.Parameter(carrier.ClrType, "observedEvenSequence");
                var operationalSequence =
                    GraphRelationalProjection.Property(filteredRow, carrier.FindProperty("Sequence")!);

                var even = Expression.Equal(
                    Expression.Modulo(
                        operationalSequence,
                        GraphRelationalProjection.Parameter(2L, typeof(long))),
                    Expression.Constant(0L));

                using (var gapInputs = MySqlGraphObservedRelation.ObservedQueryInputs.FromRelation(relation))
                using (var gaps = MySqlGraphObservedCursor.Open(
                    relation,
                    gapInputs,
                    relation
                        .Layout
                        .Fields
                        .Select(item => item.Origin)
                        .ToArray(),
                    Expression.Lambda(even, filteredRow)))
                {
                    var gapCount = 0L;

                    while (true)
                    {
                        using var page = await gaps.ReadAsync(7, cancellationToken);

                        if (page is null)
                        {
                            break;
                        }

                        gapCount += page.Count;

                        for (var ordinal = 0; ordinal < page.Count; ordinal++)
                        {
                            Assert.Equal(0L, page.NativePage.StageSequence(ordinal) % 2);
                        }
                    }

                    Assert.Equal(observed / 2, gapCount);
                }

                if (observed != 0)
                {
                    using var guardInputs = MySqlGraphObservedRelation.ObservedQueryInputs.FromRelation(relation);
                    using var guarded = MySqlGraphObservedCursor.Open(
                        relation,
                        guardInputs,
                        relation
                            .Layout
                            .Fields
                            .Select(item => item.Origin)
                            .ToArray());

                    using var guardedPage = await guarded.ReadAsync(1, cancellationToken);
                    var wrongOwner = Assert.Throws<GraphMutationRejectedException>(() =>
                        guardedPage!.NativePage.RequireObservedOwner(targetRelation));

                    Assert.Equal(GraphMutationRejectionReason.StateInvariantViolation, wrongOwner.Reason);
                }

                scratchCreates = database.Probe.Commands.Count(command =>
                    command.Sql.StartsWith("CREATE TEMPORARY TABLE ", StringComparison.Ordinal));

                await populations.ObserveAllAsync(cancellationToken);
                await relation.DisposeAsync();
                var beforeRejectedRead = database.Probe.Commands.Count;
                Assert.Throws<ObjectDisposedException>(inputs.RequireCurrent);
                Assert.Throws<ObjectDisposedException>(() => _ = relation.Query);
                Assert.Equal(beforeRejectedRead, database.Probe.Commands.Count);
            }
            finally
            {
                await relation.DisposeAsync();
            }
        }

        // Assert
        var expected = scenario switch
        {
            "empty" => 0,
            "host-filtered" => 69,
            _ => 70,
        };

        Assert.Equal(expected, observed);
        Assert.Equal(expected, total);
        Assert.Equal(
            scenario switch
            {
                "empty" => 0,
                "aliases" => 2,
                _ => 1,
            },
            claims);

        Assert.Equal(
            installed || scenario is "empty"
                ? 0
                : 2,
            scratchCreates);

        Assert.Equal(0, execution.RetainedRecords);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command =>
                command.Sql.StartsWith("UPDATE `SharedProof", StringComparison.Ordinal)
                || command.Sql.StartsWith("DELETE FROM `SharedProof", StringComparison.Ordinal)
                || command.Sql.StartsWith("INSERT INTO `SharedProof", StringComparison.Ordinal));
    }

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
        var raw = new List<string>();
        long[] counts;
        int pageCount;
        var doubledCounts = new List<long>();
        var commands = new List<(string Sql, string Address)>();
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

    /// <summary>Uses a converted canonical node domain independently of its binary physical identity.</summary>
    public sealed class ObservedCodecGraph : GraphAccess<long, NativeCode>;

    /// <summary>Retains two binary physical rows in one native CI canonical equivalence class.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ObservedCodecNode : INativeHostEntity
    {
        /// <summary>Records any forbidden Host construction.</summary>
        public ObservedCodecNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the binary physical primary coordinate.</summary>
        public string Physical { get; set; } = string.Empty;

        /// <summary>Gets or sets the converted native CI canonical coordinate.</summary>
        public NativeCode Canonical { get; set; }

        /// <summary>Gets or sets the first exact native FK target.</summary>
        public int AltA { get; set; }

        /// <summary>Gets or sets the second exact native FK target.</summary>
        public int AltB { get; set; }
    }

    /// <summary>Supplies one genuine source owner without constructing a Host payload during reads.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ObservedCodecEdge : INativeHostEntity
    {
        /// <summary>Records any forbidden Host construction.</summary>
        public ObservedCodecEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical owner coordinate.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the shared original FK field.</summary>
        public int Endpoint { get; set; }

        /// <summary>Gets or sets the source navigation.</summary>
        public ObservedCodecNode From { get; set; } = null!;

        /// <summary>Gets or sets the target navigation.</summary>
        public ObservedCodecNode To { get; set; } = null!;
    }
}
