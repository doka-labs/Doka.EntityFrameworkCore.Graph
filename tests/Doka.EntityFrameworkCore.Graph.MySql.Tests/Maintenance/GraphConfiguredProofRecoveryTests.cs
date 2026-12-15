namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises the recovered inspector through direct addresses, mapped values and global storage.</summary>
public sealed class GraphConfiguredProofRecoveryTests
{
    private static readonly string[] s_expectedStringRecoveryNodesRecoveryEdgesRecoveryInstanceProofsRecoveryEdgeProof =
        ["RecoveryNodes", "RecoveryEdges", "RecoveryInstanceProofs", "RecoveryEdgeProofs"];

    private readonly GraphDatabaseFixture _servers;

    public GraphConfiguredProofRecoveryTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }

    /// <summary>Pairs the real native profiles with complete and adversarial private owner populations.</summary>
    public static TheoryData<string, string> Cases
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
                foreach (var scenario in new[]
                    {
                        "complete",
                        "missing-instance",
                        "missing-edge",
                        "orphan",
                        "duplicate",
                    })
                {
                    result.Add(target.Alias, scenario);
                }
            }

            return result;
        }
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>
    /// Observes missing, orphan and multiply claimed private owners while accepting nullable mapped values.
    /// </summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ValidateAsync_CurrentProofs_PreserveNullableAndZeroValuesWithoutInitialization(
        string target,
        string scenario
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
        await context.Database.OpenConnectionAsync(cancellationToken);
        var definition = GraphBinding.Create(context, typeof(RecoveryGraph))
            .Descriptor;

        var node = definition.Sources.Single(source => source.Kind is GraphSourceKind.HostNode);
        var edge = definition.Sources.Single(source => source.Kind is GraphSourceKind.Edge);
        var instanceProof = GraphPrivateProofSchema.Bind(definition, null);
        var edgeProof = GraphPrivateProofSchema.Bind(definition, edge);
        Assert.Null(edge.SourceKey!.PrincipalSourcePath);
        Assert.Null(edge.TargetKey!.PrincipalSourcePath);
        await InsertAsync(
            context,
            node.Metadata,
            new Dictionary<IProperty, object?>
            {
                [node.Metadata.FindProperty(nameof(RecoveryNode.Id))!] = 1,
                [node.Metadata.FindProperty(nameof(RecoveryNode.Revision))!] = null,
                [node.Metadata.FindProperty(nameof(RecoveryNode.Incarnation))!] = null,
            },
            cancellationToken);

        await InsertAsync(
            context,
            node.Metadata,
            new Dictionary<IProperty, object?>
            {
                [node.Metadata.FindProperty(nameof(RecoveryNode.Id))!] = 2,
                [node.Metadata.FindProperty(nameof(RecoveryNode.Revision))!] = 0L,
                [node.Metadata.FindProperty(nameof(RecoveryNode.Incarnation))!] = Guid.Empty,
            },
            cancellationToken);

        await InsertAsync(
            context,
            edge.Metadata,
            new Dictionary<IProperty, object?>
            {
                [edge.Metadata.FindProperty(nameof(RecoveryEdge.Id))!] = 1,
                [edge.Metadata.FindProperty(nameof(RecoveryEdge.From))!] = 1,
                [edge.Metadata.FindProperty(nameof(RecoveryEdge.To))!] = 2,
            },
            cancellationToken);

        if (scenario is not "missing-instance")
        {
            await InsertProofAsync(context, instanceProof, 0, 0, cancellationToken);
        }

        if (scenario is not "missing-edge")
        {
            await InsertProofAsync(context, edgeProof, 1, 2, cancellationToken);
        }

        if (scenario is "orphan" or "duplicate")
        {
            await InsertProofAsync(
                context,
                edgeProof,
                scenario is "orphan"
                    ? 9
                    : 2,
                1,
                cancellationToken);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var report = await context
            .Graph<RecoveryGraph>()
            .InGraph(7L)
            .Maintenance()
            .ValidateAsync(
                new GraphValidationOptions { Areas = GraphValidationAreas.VersionProofs },
                cancellationToken);

        var unversionedNodes = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `RecoveryNodes` WHERE `Revision` IS NULL OR `Revision`=0",
            cancellationToken);

        var instanceProofRows = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `RecoveryInstanceProofs`",
            cancellationToken);

        var edgeProofRows = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `RecoveryEdgeProofs`",
            cancellationToken);

        // Assert
        Assert.Equal(GraphValidationAreas.VersionProofs, report.ValidatedAreas);
        Assert.Equal(
            scenario is "complete"
                ? 0L
                : 1L,
            report.TotalFindingCount.Value);

        Assert.All(report.Findings, finding => Assert.Equal(GraphValidationCode.VersionProof, finding.Code));
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => s_expectedStringRecoveryNodesRecoveryEdgesRecoveryInstanceProofsRecoveryEdgeProof.Any(table
                => command.Sql.StartsWith($$"""INSERT INTO `{{table}}`""", StringComparison.Ordinal)
                || command.Sql.StartsWith($$"""UPDATE `{{table}}`""", StringComparison.Ordinal)
                || command.Sql.StartsWith($$"""DELETE FROM `{{table}}`""", StringComparison.Ordinal)));

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(2L, unversionedNodes);
        Assert.Equal(
            scenario is "missing-instance"
                ? 0L
                : 1L,
            instanceProofRows);

        Assert.Equal(
            scenario switch
            {
                "missing-edge" => 0L,
                "orphan" or "duplicate" => 2L,
                _ => 1L,
            },
            edgeProofRows);
    }

    private static async Task InsertProofAsync(
        NativeContext context,
        GraphPrivateProofSchema.Binding binding,
        int from,
        int to,
        CancellationToken cancellationToken
    )
    {
        var values = binding.Components.ToDictionary(property => property, _ => (object?)Guid.Empty);

        for (var index = 0; index < binding.Address.Count; index++)
        {
            var origin = binding
                .Origins[index]
                .Uses[0];

            values.Add(
                binding.Address[index],
                origin switch
                {
                    GraphPrivateProofSchema.GraphOrigin => 7L,
                    GraphPrivateProofSchema.EndpointOrigin endpoint => ReferenceEquals(
                        endpoint.Key,
                        binding.Owner!.SourceKey)
                        ? from
                        : to,
                    GraphPrivateProofSchema.LiteralOrigin literal => literal.Literal.Value,
                    _ => throw new InvalidOperationException("The direct fixture lost its declared address origin."),
                });
        }

        await InsertAsync(context, binding.Source.Metadata, values, cancellationToken);
    }

    private static async Task InsertAsync(
        NativeContext context,
        IEntityType metadata,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken
    )
    {
        var table = new MySqlGraphMutationTable(metadata, context.GetService<ISqlGenerationHelper>());
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        List<string> parameters = [];
        List<string> columns = [];

        foreach (var (property, value) in values)
        {
            var name = "recoverySeed" + parameters.Count.ToString(CultureInfo.InvariantCulture);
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

        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<RecoveryNode>()
            .ToTable("RecoveryNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<RecoveryNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<RecoveryEdge>()
            .ToTable("RecoveryEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<RecoveryEdge>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model.HasGraph<RecoveryGraph>(graph =>
        {
            graph
                .IsUndirected()
                .FixedInstance(7L)
                .PrivateInstanceProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("RecoveryInstanceProofs"));

            graph.HostNodes<RecoveryNode>(node => node
                .HasNodeKey(row => row.Id)
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation));

            graph.Edges<RecoveryEdge>(edge => edge
                .HasSource(row => row.From)
                .HasTarget(row => row.To)
                .PrivateProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("RecoveryEdgeProofs")));
        });
    }

    /// <summary>Uses direct scalar endpoints and optional current proof storage.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RecoveryGraph : GraphAccess<long, int>;

    /// <summary>Supplies nullable mapped proof values without a complete Host-read proof declaration.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RecoveryNode : INativeHostEntity
    {
        /// <summary>Records forbidden Host materialization during proof observation.</summary>
        public RecoveryNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the current node identity.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets a nullable current revision.</summary>
        public long? Revision { get; set; }

        /// <summary>Gets or sets a nullable current incarnation.</summary>
        public Guid? Incarnation { get; set; }
    }

    /// <summary>Supplies direct endpoints with an independent physical locator.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RecoveryEdge : INativeHostEntity
    {
        /// <summary>Records forbidden Host materialization during proof observation.</summary>
        public RecoveryEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the complete physical locator.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the direct source identity.</summary>
        public int From { get; set; }

        /// <summary>Gets or sets the direct target identity.</summary>
        public int To { get; set; }
    }
}
