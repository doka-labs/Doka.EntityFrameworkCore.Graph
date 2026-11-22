namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Preserves every principal interpretation when undirected endpoints share one physical column.</summary>
public sealed class GraphPrivateProofSharedCoordinateTests
{
    private static readonly bool[] s_expectedBoolFalseFalseTrueTrue = [false, false, true, true];

    private static readonly string[] s_expectedStringSharedProofNodesSharedProofEdgesSharedProofStorage =
        ["SharedProofNodes", "SharedProofEdges", "SharedProofStorage"];

    private readonly GraphDatabaseFixture _servers;

    public GraphPrivateProofSharedCoordinateTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }

    /// <summary>Uses every selected real native profile.</summary>
    public static TheoryData<string> Targets
    {
        get
        {
            var result = new TheoryData<string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias);
            }

            return result;
        }
    }

    /// <summary>Exercises complete, absent participating and ambiguous canonical principal facts.</summary>
    public static TheoryData<string, string> AgreementCases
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
                foreach (var scenario in new[] { "complete", "missing", "ambiguous", "graph-filtered" })
                {
                    result.Add(target.Alias, scenario);
                }
            }

            return result;
        }
    }

    /// <summary>Executes every coalesced use through the genuine sealed owner-page scalar projection.</summary>
    [Theory]
    [MemberData(nameof(AgreementCases))]
    public async Task InspectAsync_NativeAddressAgreement_RejectsAFirstPrincipalOnlyReverse(
        string target,
        string scenario
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        Action<ModelBuilder> configure = scenario switch
        {
            "complete" => Configure,
            "missing" => ConfigureMissing,
            "ambiguous" => ConfigureAmbiguous,
            "graph-filtered" => ConfigureGraphFiltered,
            _ => throw new InvalidOperationException("The address agreement scenario is unknown."),
        };

        await using var database = await _servers.CreateDatabaseAsync(
            target,
            configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, cancellationToken);

        if (scenario == "ambiguous")
        {
            await MaintenanceFixture.ExecuteAsync(
                context,
                "UPDATE `SharedProofNodes` SET `Id`=2 WHERE `Id`=3",
                cancellationToken);
        }

        Assert.Equal(
            scenario == "ambiguous"
                ? 2L
                : 1L,
            await MaintenanceFixture.ScalarAsync(
                context,
                "SELECT COUNT(*) FROM `SharedProofNodes` WHERE `Id`=2",
                cancellationToken));

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var definition = GraphBinding.Create(context, typeof(SharedProofGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 2048 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            definition,
            execution,
            boundary,
            cancellationToken);

        var source = definition.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        _ = definition.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Node);
        var binding = GraphPrivateProofSchema.Bind(definition.Descriptor, source);
        bool forward;
        bool reverse;
        EdgeKind? kind;
        long[] claims;
        using var observation = database.Probe.Observe();

        // Act
        using (var scope = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            definition,
            7L,
            GraphPrivateProofSchema.RequiredSources(definition.Descriptor),
            null,
            cancellationToken,
            [binding]))
        using (var features = new MySqlGraphFeatureSource(scope))
        using (var owners = features.Open(source))
        using (var page = await owners.ReadAsync(1, cancellationToken)
            ?? throw new InvalidOperationException("The actual shared-coordinate owner is absent."))
        {
            await using var populations = new MySqlGraphObservedRelations(scope);
            var sourcePurpose = scope.CanonicalPrincipal(source, source.SourceKey!);
            Assert.Throws<GraphMutationRejectedException>(() => populations.Require(sourcePurpose));
            var from = await populations.GetAsync(sourcePurpose, cancellationToken);
            var to = await populations.GetAsync(scope.CanonicalPrincipal(source, source.TargetKey!), cancellationToken);

            MySqlGraphObservedRelation Principal(
                GraphSourceDescriptor dependent,
                GraphKeyDescriptor endpoint
            )
            {
                Assert.Same(source, dependent);

                return true switch
                {
                    _ when ReferenceEquals(endpoint, source.SourceKey) => from,
                    _ when ReferenceEquals(endpoint, source.TargetKey) => to,
                    _ => throw new InvalidOperationException("The address selected another endpoint purpose."),
                };
            }

            Assert.Same(from, populations.Require(sourcePurpose));
            var projection = MySqlGraphPrivateProofAddressAgreement.CreateObserved(
                definition.Descriptor,
                source,
                binding,
                7L,
                Principal);

            await page.EnsureNativeRelationAsync(cancellationToken);
            using var inputs = MySqlGraphObservedRelation.ObservedQueryInputs.FromOwner(
                frame,
                definition,
                page.NativeRelation,
                [from, to]);

            using var values = await features.ProjectObservedScalarsAsync(
                page,
                projection.Row,
                projection.Reads,
                inputs,
                cancellationToken);

            var actual = Assert.Single(values.Rows);
            forward = Assert.IsType<bool>(actual[projection.Forward]);
            reverse = Assert.IsType<bool>(actual[projection.Reverse!.Value]);
            kind = (EdgeKind?)actual[projection.Kind!.Value];
            var addressClaims = projection
                .Claims
                .Where(claim => !claim.CanonicalInput)
                .ToArray();

            claims = addressClaims
                .Select(claim => Assert.IsType<long>(actual[claim.Read]))
                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();

            Assert.Equal(s_expectedBoolFalseFalseTrueTrue, addressClaims.Select(claim => claim.Reversed));
            var inputClaims = projection
                .Claims
                .Where(claim => claim.CanonicalInput)
                .ToArray();

            Assert.Equal(2, inputClaims.Length);
            Assert.Equal(
                scenario == "missing"
                    ? new long[] { 0, 1 }
                    : new long[] { 1, 1 },
                inputClaims.Select(claim => Assert.IsType<long>(actual[claim.Read])));

            using var stored = scope.OpenProofSource(binding);
            using var domains = await MySqlGraphPrivateProofDomains.OpenAsync(
                scope,
                binding,
                stored.Columns,
                cancellationToken);

            using (var point = await MySqlGraphPrivateProofOwnerRead.OpenObservedAsync(
                scope,
                features,
                stored,
                domains,
                page,
                0,
                forward,
                reverse,
                Principal,
                cancellationToken))
            using (var answer = await stored.ReadGroupsAsync([point.Group], cancellationToken))
            {
                Assert.NotNull(answer);
                Assert.Equal(1, answer.Count);
                Assert.True(answer.Matches(0, 0));
            }

            using (var proofs = stored.OpenCursor())
            using (var proofPage = await proofs.ReadAsync(4, cancellationToken)
                ?? throw new InvalidOperationException("The actual private rows are absent."))
            {
                Assert.Equal(2, proofPage.Count);
                var ownerCoordinate = binding.Address.Single(property => property.Name == "OwnerAddress0");

                for (var proofOrdinal = 0; proofOrdinal < proofPage.Count; proofOrdinal++)
                {
                    var forwardPresent = await MySqlGraphPrivateProofMembership.ExistsObservedAsync(
                        scope,
                        binding,
                        domains,
                        proofPage,
                        proofOrdinal,
                        false,
                        null,
                        Principal,
                        cancellationToken);

                    var reversePresent = await MySqlGraphPrivateProofMembership.ExistsObservedAsync(
                        scope,
                        binding,
                        domains,
                        proofPage,
                        proofOrdinal,
                        true,
                        null,
                        Principal,
                        cancellationToken);

                    Assert.Equal(
                        Assert.IsType<int>(proofPage.Value(proofOrdinal, ownerCoordinate)) == 10,
                        forwardPresent);

                    Assert.False(reversePresent);
                }
            }

            foreach (var claim in addressClaims.Where(claim => claim.Reversed))
            {
                var selected = GraphPrivateProofSchema.Project(binding, claim.Coordinate, claim.Use, true);
                var retained = execution.RetainedRecords;
                var commands = database.Probe.Commands.Count;
                using var canceled = new CancellationTokenSource();
                await canceled.CancelAsync();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    MySqlGraphPrivateProofPrincipalRead
                        .OpenObservedAsync(
                            scope,
                            features,
                            binding,
                            page,
                            0,
                            claim.Coordinate,
                            claim.Use,
                            true,
                            (_, _) => throw new InvalidOperationException(
                                "A canceled principal read consulted a principal query."),
                            canceled.Token)
                        .AsTask());

                Assert.Equal(retained, execution.RetainedRecords);
                Assert.Equal(commands, database.Probe.Commands.Count);
                var reader = await MySqlGraphPrivateProofPrincipalRead.OpenObservedAsync(
                    scope,
                    features,
                    binding,
                    page,
                    0,
                    claim.Coordinate,
                    claim.Use,
                    true,
                    Principal,
                    cancellationToken);

                MySqlGraphPhysicalSource.ProviderOperand? operand;

                try
                {
                    Assert.Equal((int)Math.Min(2L, (long)actual[claim.Read]!), reader.Count);

                    if (reader.Count != 1)
                    {
                        Assert.Throws<GraphMutationRejectedException>(reader.Operand);

                        continue;
                    }

                    operand = reader.Operand();
                    Assert.Same(selected.Property, operand.Property);
                    Assert.False(operand.IsNull(frame));
                    var parameter = operand.Parameter(operand.Property, "observedPrincipal");
                    await using var command = context
                        .Database
                        .GetDbConnection()
                        .CreateCommand();

                    command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();
                    command.CommandText = "SELECT @observedPrincipal";
                    command.Parameters.Add(MySqlGraphCommand.BindNativeParameter(command, parameter));
                    await using var native = await command.ExecuteReaderAsync(cancellationToken);
                    Assert.True(await native.ReadAsync(cancellationToken));
                    Assert.Equal(
                        operand.Property.Name == nameof(SharedProofNode.AltA)
                            ? 30
                            : 20,
                        native.GetInt32(0));

                    Assert.False(await native.ReadAsync(cancellationToken));
                }
                finally
                {
                    reader.Dispose();
                }

                var commandsAfterRelease = database.Probe.Commands.Count;
                Assert.Throws<ObjectDisposedException>(() => _ = reader.Count);
                Assert.Throws<ObjectDisposedException>(reader.Operand);

                if (operand is not null)
                {
                    Assert.Throws<ObjectDisposedException>(() => operand.IsNull(frame));
                }

                Assert.Equal(commandsAfterRelease, database.Probe.Commands.Count);
            }
        }

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.True(forward);
        Assert.False(reverse);
        Assert.Equal(EdgeKind.Undirected, kind);
        var expected = scenario switch
        {
            "missing" => new long[] { 1, 0, 0, 1 },
            "ambiguous" => [1, 1, 2, 1],
            _ => [1, 1, 1, 1],
        };

        Assert.Equal(expected, claims);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command =>
                s_expectedStringSharedProofNodesSharedProofEdgesSharedProofStorage.Any(table =>
                    command.Sql.StartsWith($$"""INSERT INTO `{{table}}`""", StringComparison.Ordinal)
                    || command.Sql.StartsWith($$"""UPDATE `{{table}}`""", StringComparison.Ordinal)
                    || command.Sql.StartsWith($$"""DELETE FROM `{{table}}`""", StringComparison.Ordinal)));

        Assert.Equal(
            3L,
            await MaintenanceFixture.ScalarAsync(
                context,
                "SELECT COUNT(*) FROM `SharedProofNodes`",
                cancellationToken));

        Assert.Equal(
            2L,
            await MaintenanceFixture.ScalarAsync(
                context,
                "SELECT COUNT(*) FROM `SharedProofStorage`",
                cancellationToken));

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.True(boundary.EffectsMayHaveDispatched);
    }

    /// <summary>
    /// Demonstrates that a first-principal reverse candidate does not prove the complete native identity.
    /// </summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ScalarAsync_NativeSharedColumnOracle_RequiresBothPrincipalCorrespondences(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, cancellationToken);

        // Act
        var forward = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `SharedProofStorage` WHERE `GraphAddress0`=7 AND `OwnerAddress0`=10",
            cancellationToken);

        var firstReverse = await MaintenanceFixture.ScalarAsync(
            context,
            """
            SELECT COUNT(*)
            FROM `SharedProofStorage` AS p
            INNER JOIN `SharedProofNodes` AS n ON n.`Id`=2 AND n.`AltA`=p.`OwnerAddress0`
            WHERE p.`GraphAddress0`=7
            """,
            cancellationToken);

        var completeReverse = await MaintenanceFixture.ScalarAsync(
            context,
            """
            SELECT COUNT(*)
            FROM `SharedProofStorage` AS p
            INNER JOIN `SharedProofNodes` AS s ON s.`Id`=2 AND s.`AltA`=p.`OwnerAddress0`
            INNER JOIN `SharedProofNodes` AS t ON t.`Id`=1 AND t.`AltB`=p.`OwnerAddress0`
            WHERE p.`GraphAddress0`=7
            """,
            cancellationToken);

        var completeIdentity = await MaintenanceFixture.ScalarAsync(
            context,
            """
            SELECT COUNT(*)
            FROM `SharedProofStorage` AS p
            INNER JOIN `SharedProofNodes` AS s ON s.`AltA`=p.`OwnerAddress0`
            INNER JOIN `SharedProofNodes` AS t ON t.`AltB`=p.`OwnerAddress0`
            WHERE p.`GraphAddress0`=7 AND ((s.`Id`=1 AND t.`Id`=2) OR (s.`Id`=2 AND t.`Id`=1))
            """,
            cancellationToken);

        // Assert
        Assert.Equal(1L, forward);
        Assert.Equal(1L, firstReverse);
        Assert.Equal(0L, completeReverse);
        Assert.Equal(1L, completeIdentity);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>
    /// Counts the foreign private row once without turning one matching alternate key into a reverse owner.
    /// </summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ValidateAsync_PrivateSharedColumnValidation_PreservesAllEndpointUses(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var report = await context
            .Graph<SharedProofGraph>()
            .InGraph(7L)
            .Maintenance()
            .ValidateAsync(
                new GraphValidationOptions { Areas = GraphValidationAreas.VersionProofs },
                cancellationToken);

        // Assert
        Assert.Equal(GraphValidationAreas.VersionProofs, report.ValidatedAreas);
        Assert.Equal(1L, report.TotalFindingCount.Value);
        Assert.Equal(
            GraphValidationCode.VersionProof,
            Assert.Single(report.Findings)
                .Code);

        Assert.DoesNotContain(
            database.Probe.Commands,
            command =>
                s_expectedStringSharedProofNodesSharedProofEdgesSharedProofStorage.Any(table =>
                    command.Sql.StartsWith($$"""INSERT INTO `{{table}}`""", StringComparison.Ordinal)
                    || command.Sql.StartsWith($$"""UPDATE `{{table}}`""", StringComparison.Ordinal)
                    || command.Sql.StartsWith($$"""DELETE FROM `{{table}}`""", StringComparison.Ordinal)));

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    private static async Task SeedAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            "INSERT INTO `SharedProofNodes` (`Id`,`AltA`,`AltB`) VALUES (1,10,20),(2,30,10),(3,40,30)",
            cancellationToken);

        await InsertObservedEdgeAsync(context, (1, 10, 20), (2, 30, 10), cancellationToken);
        var definition = GraphBinding.Create(context, typeof(SharedProofGraph))
            .Descriptor;

        var source = definition.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var binding = GraphPrivateProofSchema.Bind(definition, source);
        Assert.Same(
            source.SourceKey!.DependentForeignKey[0].Metadata,
            source.TargetKey!.DependentForeignKey[0].Metadata);

        Assert.NotSame(source.SourceKey.PrincipalKey[0].Metadata, source.TargetKey.PrincipalKey[0].Metadata);
        Assert.Equal(2, binding.Address.Count);
        Assert.Empty(binding.Source.Metadata.GetForeignKeys());
        var properties = binding
            .Address
            .Concat(binding.Components)
            .ToArray();

        var table = StoreObjectIdentifier.Table(
            binding.Source.Metadata.GetTableName()!,
            binding.Source.Metadata.GetSchema());

        var helper = context.GetService<ISqlGenerationHelper>();

        foreach (var endpoint in new[] { 10, 30 })
        {
            var values = new object?[] { 7L, endpoint, Guid.Empty };
            Assert.Equal(properties.Length, values.Length);
            await using var command = context
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
            var columns = new string[properties.Length];
            var parameters = new string[properties.Length];

            for (var index = 0; index < properties.Length; index++)
            {
                var property = properties[index];
                columns[index] = helper.DelimitIdentifier(property.GetColumnName(table)!);
                parameters[index] = $$"""@value{{index.ToString(CultureInfo.InvariantCulture)}}""";
                command.Parameters.Add(
                    property
                        .GetRelationalTypeMapping()
                        .CreateParameter(
                            command,
                            parameters[index],
                            values[index],
                            property.IsNullable));
            }

            command.CommandText = $$"""
                INSERT INTO {{helper.DelimitIdentifier(table.Name, table.Schema)}}
                ({{string.Join(',', columns)}})
                VALUES ({{string.Join(',', parameters)}})
                """;

            await command.PrepareAsync(cancellationToken);
            Assert.True(
                Assert.IsType<MySqlCommand>(command)
                    .IsPrepared);

            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    /// <summary>Seeds every actual finalized navigation FK while preserving both intended principal rows.</summary>
    internal static async Task InsertObservedEdgeAsync(
        NativeContext context,
        (int Id, int AltA, int AltB) from,
        (int Id, int AltA, int AltB) to,
        CancellationToken cancellationToken
    )
    {
        var entity = context.Model.FindEntityType(typeof(SharedProofEdge))
            ?? throw new InvalidOperationException("The actual fixture edge mapping is absent.");

        var values = new Dictionary<IProperty, object?>
        {
            [entity.FindProperty(nameof(SharedProofEdge.Id))!] = 1,
            [entity.FindProperty(nameof(SharedProofEdge.Endpoint))!] = 10,
        };

        Add(nameof(SharedProofEdge.From), from);
        Add(nameof(SharedProofEdge.To), to);
        var helper = context.GetService<ISqlGenerationHelper>();
        var table = new MySqlGraphMutationTable(entity, helper);
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        var columns = new List<string>();
        var parameters = new List<string>();

        foreach (var (property, value) in values)
        {
            var name = $$"""observedEdge{{parameters.Count.ToString(CultureInfo.InvariantCulture)}}""";
            columns.Add(table.Column(property));
            parameters.Add($$"""@{{name}}""");
            command.Parameters.Add(
                MySqlGraphCommand.BindNativeParameter(
                    command,
                    new MySqlGraphParameter(name, property.GetRelationalTypeMapping(), value, property.IsNullable)));
        }

        command.CommandText = $$"""
            INSERT INTO {{table.Address}} ({{string.Join(',', columns)}})
            VALUES ({{string.Join(',', parameters)}})
            """;

        await command.PrepareAsync(cancellationToken);
        Assert.True(
            Assert.IsType<MySqlCommand>(command)
                .IsPrepared);

        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));

        void Add(
            string name,
            (int Id, int AltA, int AltB) principal
        )
        {
            var foreignKey = entity.FindNavigation(name)
                    ?.ForeignKey
                ?? throw new InvalidOperationException("The actual fixture navigation FK is absent.");

            for (var index = 0; index < foreignKey.Properties.Count; index++)
            {
                var property = foreignKey.Properties[index];
                var value = foreignKey.PrincipalKey.Properties[index].Name switch
                {
                    nameof(SharedProofNode.Id) => principal.Id,
                    nameof(SharedProofNode.AltA) => principal.AltA,
                    nameof(SharedProofNode.AltB) => principal.AltB,
                    _ => throw new InvalidOperationException("The fixture FK selected an unexpected principal field."),
                };

                if (values.TryGetValue(property, out var existing))
                {
                    Assert.Equal(existing, value);
                }
                else
                {
                    values.Add(property, value);
                }
            }
        }
    }

    internal static void ConfigureObservedFixture(
        ModelBuilder model,
        bool ambiguous
    ) => Configure(model, ambiguous);

    private static void Configure(
        ModelBuilder model
    ) => Configure(model, ambiguous: false);

    private static void ConfigureMissing(
        ModelBuilder model
    )
    {
        Configure(model);
        model
            .Entity<SharedProofNode>()
            .HasQueryFilter(row => row.Id != 2);
    }

    private static void ConfigureGraphFiltered(
        ModelBuilder model
    )
    {
        Configure(model);
        model.HasGraph<SharedProofGraph>(graph => graph.Nodes<SharedProofNode>(node =>
            node.WhereSource(row => row.Id != 2)));
    }

    private static void ConfigureAmbiguous(
        ModelBuilder model
    ) => Configure(model, ambiguous: true);

    private static void Configure(
        ModelBuilder model,
        bool ambiguous
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        var node = model
            .Entity<SharedProofNode>()
            .ToTable("SharedProofNodes")
            .UseStorageEngine("InnoDB");

        if (ambiguous)
        {
            node.HasKey(row => row.AltA);
        }
        else
        {
            node.HasKey(row => row.Id);
        }

        model
            .Entity<SharedProofNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<SharedProofNode>()
            .HasAlternateKey(row => row.AltA);

        model
            .Entity<SharedProofNode>()
            .HasAlternateKey(row => row.AltB);

        model
            .Entity<SharedProofEdge>()
            .ToTable("SharedProofEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<SharedProofEdge>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<SharedProofEdge>()
            .HasOne(row => row.From)
            .WithMany()
            .HasPrincipalKey(row => row.AltA)
            .HasForeignKey(row => row.Endpoint)
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<SharedProofEdge>()
            .HasOne(row => row.To)
            .WithMany()
            .HasPrincipalKey(row => row.AltB)
            .HasForeignKey(row => row.Endpoint)
            .OnDelete(DeleteBehavior.Restrict);

        model.HasGraph<SharedProofGraph>(graph =>
        {
            graph
                .IsUndirected()
                .FixedInstance(7L);

            graph.Nodes<SharedProofNode>(nodes =>
            {
                nodes.HasNodeKey(row => row.Id);

                if (ambiguous)
                {
                    nodes.WhereSource(row => row.Id > 0);
                }
            });

            graph.Edges<SharedProofEdge>(edge => edge
                .HasSourceReference(row => row.From)
                .HasTargetReference(row => row.To)
                .PrivateProofs(proof => proof
                    .Version()
                    .ToTable("SharedProofStorage")));
        });
    }

    /// <summary>Uses the existing simple undirected graph contract.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SharedProofGraph : GraphAccess<long, int> { }

    /// <summary>Offers distinct native alternate coordinates for the same canonical node family.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SharedProofNode : INativeHostEntity
    {
        /// <summary>Records forbidden Host materialization during validation.</summary>
        public SharedProofNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the canonical node identity.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the source relationship's actual native principal coordinate.</summary>
        public int AltA { get; set; }

        /// <summary>Gets or sets the target relationship's actual native principal coordinate.</summary>
        public int AltB { get; set; }
    }

    /// <summary>Maps one physical dependent field through two independently declared principal keys.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SharedProofEdge : INativeHostEntity
    {
        /// <summary>Records forbidden Host materialization during validation.</summary>
        public SharedProofEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the complete physical edge locator.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the genuinely shared source and target relationship column.</summary>
        public int Endpoint { get; set; }

        /// <summary>Gets or sets the source principal reference.</summary>
        public SharedProofNode From { get; set; } = null!;

        /// <summary>Gets or sets the target principal reference.</summary>
        public SharedProofNode To { get; set; } = null!;
    }
}
