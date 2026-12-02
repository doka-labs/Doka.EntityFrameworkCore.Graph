namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Preserves every principal interpretation when undirected endpoints share one physical column.</summary>
public sealed partial class GraphPrivateProofSharedCoordinateTests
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
            object?[] values = [7L, endpoint, Guid.Empty];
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
        List<string> columns = [];
        List<string> parameters = [];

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
    public sealed class SharedProofGraph : GraphAccess<long, int>;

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
