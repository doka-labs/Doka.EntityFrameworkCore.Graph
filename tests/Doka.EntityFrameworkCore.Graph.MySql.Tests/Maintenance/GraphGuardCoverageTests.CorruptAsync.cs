namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    private static async Task CorruptAsync(
        NativeContext context,
        GraphModelDescriptor descriptor,
        bool named,
        string corruption,
        CancellationToken cancellationToken
    )
    {
        var arc = named
            ? "Maint_MultiArc"
            : "Maint_SimpleArc";

        if (corruption is "missing-arc")
        {
            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""DELETE FROM `{{arc}}` WHERE `S0` = 7 AND `Generation` = 1 LIMIT 1""",
                cancellationToken);

            return;
        }

        if (corruption is "incomplete-coverage" or "missing-active")
        {
            // WHY: The native CHECK/FK correctly reject an incoherent active tuple. A real
            // recoverable state first withdraws the complete nullable active relationship.
            await MaintenanceFixture.ExecuteAsync(
                context,
                """
                UPDATE `Maint_Scope` SET `ActiveGeneration` = NULL, `ActiveShape` = NULL, `ActiveProof` =
                NULL
                WHERE `S0` = 7
                """,
                cancellationToken);

            if (corruption is "incomplete-coverage")
            {
                await MaintenanceFixture.ExecuteAsync(
                    context,
                    "UPDATE `Maint_Generation` SET `CoverageValidated` = 0 WHERE `S0` = 7 AND `Generation` = 1",
                    cancellationToken);
            }

            return;
        }

        if (corruption is "withdrawn-isolate")
        {
            await MaintenanceFixture.ExecuteAsync(
                context,
                "UPDATE `MaintNodes` SET `Enabled` = 0 WHERE `GraphId` = 7 AND `Id` = 'lonely'",
                cancellationToken);

            return;
        }

        if (corruption is "zero-isolate")
        {
            await MaintenanceFixture.ExecuteAsync(
                context,
                "UPDATE `Maint_CompactNode` SET `Node` = 0 WHERE `S0` = 7 AND `Generation` = 1 AND `N0` = 'lonely'",
                cancellationToken);

            return;
        }

        if (corruption is "missing-original-map")
        {
            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""DELETE FROM `{{arc}}` WHERE `S0` = 7 AND `Generation` = 1""",
                cancellationToken);

            if (named)
            {
                await MaintenanceFixture.ExecuteAsync(
                    context,
                    "DELETE FROM `Maint_MultiOwner` WHERE `S0` = 7 AND `Generation` = 1",
                    cancellationToken);
            }

            await MaintenanceFixture.ExecuteAsync(
                context,
                "DELETE FROM `Maint_CompactOriginal` WHERE `S0` = 7 AND `Generation` = 1 LIMIT 1",
                cancellationToken);

            return;
        }

        var tableRole = named
            ? GraphAdjacencyTableRole.MultiArc
            : GraphAdjacencyTableRole.SimpleArc;

        var role = descriptor.Adjacency!.Tables.Single(table => table.Role == tableRole);
        var metadata = context.Model.FindEntityType(role.EntityName)
            ?? throw new InvalidOperationException("The actual installed arc role is absent.");

        var table = new MySqlGraphMutationTable(metadata, context.GetService<ISqlGenerationHelper>());
        var directed = corruption is "coherent-directed";
        var compact = descriptor
            .Adjacency
            .Tables
            .Any(adjacencyTable => adjacencyTable.Role is GraphAdjacencyTableRole.CompactNode);

        var originalHex = directed
            ? "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"
            : "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB";

        string originalPredicate;

        if (named)
        {
            originalPredicate = $$"""`arc`.`L0` = UNHEX('{{originalHex}}')""";
        }
        else
        {
            var original = descriptor.Adjacency.Originals.Single();
            var position = original
                .ScopedPrincipalTuple
                .Select((property, index) => (property, index))
                .Single(item => item.property.Name == nameof(MaintenanceFixture.Original.StorageId))
                .index;

            var witness = original.WitnessTuple[position].Metadata;

            if (descriptor.Adjacency.Tables.Any(candidate => candidate.Role is GraphAdjacencyTableRole.CompactOriginal))
            {
                var mapRole = descriptor.Adjacency.Tables.Single(candidate =>
                    candidate.Role is GraphAdjacencyTableRole.CompactOriginal);

                var mapMetadata = context.Model.FindEntityType(mapRole.EntityName)
                    ?? throw new InvalidOperationException("The original-map role is absent.");

                var map = new MySqlGraphMutationTable(mapMetadata, context.GetService<ISqlGenerationHelper>());
                originalPredicate = $$"""
                    `arc`.`Original` = (SELECT `Original`
                    FROM {{map.Address}}
                    WHERE `S0` = 7 AND `Generation` = 1 AND {{map.Column(witness)}} = UNHEX('{{originalHex}}'))
                    """;
            }
            else
            {
                originalPredicate = $$"""{{table.Column(witness, "arc")}} = UNHEX('{{originalHex}}')""";
            }
        }

        const GraphAdjacencyEndpointSide side = GraphAdjacencyEndpointSide.To;
        await RewriteAsync(side, 0, operationCancellationToken: cancellationToken);

        if (!directed)
        {
            await RewriteAsync(GraphAdjacencyEndpointSide.From, 1, operationCancellationToken: cancellationToken);
        }

        async Task RewriteAsync(
            GraphAdjacencyEndpointSide endpointSide,
            int orientation,
            CancellationToken operationCancellationToken
        )
        {
            List<string> values = [];

            if (compact)
            {
                values.Add(
                    $$"""
                    {{table.Column(
                        table.Property(
                            endpointSide is GraphAdjacencyEndpointSide.From
                                ? "FromNode"
                                : "ToNode"),
                        "arc")}} = (SELECT `Node`
                    FROM `Maint_CompactNode`
                    WHERE `S0` = 7 AND `Generation` = 1 AND `N0` = 'lonely')
                    """);
            }
            else
            {
                var endpoint = descriptor.Adjacency.Endpoints.First(candidate => candidate.Side == endpointSide);
                var assigned = new HashSet<IProperty>();

                for (var index = 0; index < endpoint.PrincipalTuple.Count; index++)
                {
                    var destination = endpoint.WitnessTuple[index].Metadata;
                    var source = endpoint.PrincipalTuple[index].Metadata;
                    values.Add(
                        $$"""
                        {{table.Column(destination, "arc")}} =
                        `node`.`{{source.GetColumnName(StoreObjectIdentifier.Table("MaintNodes"))}}`
                        """);

                    assigned.Add(destination);
                }

                // WHY: Deduplicate canonical destinations against the same assigned set used by the preceding tuple
                // phase.
                // ReSharper disable once ForCanBeConvertedToForeach
                // ReSharper disable once LoopCanBeConvertedToQuery
                for (var index = 0; index < endpoint.CanonicalEqualityTuple.Count; index++)
                {
                    var destination = endpoint.CanonicalEqualityTuple[index].Metadata;

                    if (assigned.Add(destination))
                    {
                        values.Add($$"""{{table.Column(destination, "arc")}} = `node`.`Id`""");
                    }
                }
            }

            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""
                UPDATE {{table.Address}} AS `arc` CROSS JOIN `MaintNodes` AS `node` SET
                {{string.Join(", ", values)}}
                WHERE `node`.`GraphId` = 7 AND `node`.`Id` = 'lonely' AND `arc`.`S0` = 7 AND
                `arc`.`Generation` = 1 AND {{originalPredicate}} AND `arc`.`Orientation` =
                {{orientation.ToString(CultureInfo.InvariantCulture)}} AND `arc`.`Kind` = {{((byte)(directed
                    ? EdgeKind.Directed
                    : EdgeKind.Undirected)).ToString(CultureInfo.InvariantCulture)}}
                """,
                operationCancellationToken);
        }
    }

    private sealed record ProtectedOriginalOperation(
        GraphBinding Binding,
        Func<MySqlGraphMutationScope, CancellationToken, ValueTask<MySqlGraphWriteProtection>> Protect
    );

    /// <summary>Suppresses one real selected derived DML command while reporting a fabricated affected count.</summary>
    private sealed class SuppressedDerivedWrite : DbCommandInterceptor
    {
        internal bool Armed { get; set; }
        internal bool Invoked { get; private set; }
        internal string Prefix { get; set; } = "unarmed";

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed
                && !Invoked
                && command.CommandText.StartsWith(Prefix, StringComparison.Ordinal))
            {
                Invoked = true;

                return ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(1));
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Provides a scoped auxiliary source with a complete physical locator and declared owner.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SourceControlWindow
    {
        /// <summary>Gets or sets the complete graph scope.</summary>
        public string Tenant { get; set; } = string.Empty;

        /// <summary>Gets or sets the physical row identifier within its scope.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the declared original owner.</summary>
        public long Edge { get; set; }

        /// <summary>Gets or sets the inclusive stored UTC bound.</summary>
        public DateTime? Start { get; set; }

        /// <summary>Gets or sets the exclusive stored UTC bound.</summary>
        public DateTime? End { get; set; }
    }

    /// <summary>Provides actual mapped graph instances for the normal string-scope contract.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SourceControlInstance
    {
        /// <summary>Gets or sets the complete graph instance identity.</summary>
        public string Id { get; set; } = string.Empty;
    }

    /// <summary>Provides a physical UTF8 scope shared by the graph and point roles.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SourceControlNode
    {
        /// <summary>Gets or sets the graph scope.</summary>
        public string Tenant { get; set; } = string.Empty;

        /// <summary>Gets or sets the canonical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets ordinary source participation.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Provides a separate real InnoDB root for metadata-only source tests.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SourceControlEdge
    {
        /// <summary>Gets or sets the graph scope.</summary>
        public string Tenant { get; set; } = string.Empty;

        /// <summary>Gets or sets the canonical edge identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the source identity.</summary>
        public long From { get; set; }

        /// <summary>Gets or sets the target identity.</summary>
        public long To { get; set; }
    }

    /// <summary>Declares only the actual source roles used by these native controls.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SourceControlGraph : GraphAccess<string, long, long>;

    private sealed class SourceScopeCodec
    {
        internal string NativeScope { get; set; } = "ALPHA";
        internal int Calls { get; private set; }

        internal string Encode(
            string value
        )
        {
            Calls++;

            return value is "LOGICAL"
                ? NativeScope
                : value;
        }
    }

    /// <summary>Separates logical named identity from the physical primary key.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class NamedOriginalClaimGraph : GraphAccess<long, string, string>;

    /// <summary>Uses complete endpoint/kind simple identities over native Unicode strings.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SimpleOriginalClaimGraph : GraphAccess<long, string>;

    /// <summary>Supplies a source with independent one-to-many and skip-navigation read dependencies.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FootprintNode
    {
        /// <summary>Gets or sets the complete physical and canonical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the complete graph scope.</summary>
        public long DomainId { get; set; }

        /// <summary>Gets the actual one-to-many participation dependency.</summary>
        public List<FootprintRule> Rules { get; } = [];

        /// <summary>Gets the actual skip-navigation participation dependency.</summary>
        public List<FootprintTag> Tags { get; } = [];
    }

    /// <summary>Supplies a declared ordinary navigation dependency.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FootprintRule
    {
        /// <summary>Gets or sets the physical identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the domain advanced by a Host writer.</summary>
        public long DomainId { get; set; }

        /// <summary>Gets or sets the related source node.</summary>
        public long NodeId { get; set; }

        /// <summary>Gets or sets participation.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Supplies the target of an actual EF skip navigation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FootprintTag
    {
        /// <summary>Gets or sets the physical identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the domain advanced by a Host writer.</summary>
        public long DomainId { get; set; }

        /// <summary>Gets or sets participation.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Supplies the actual mapped join entity whose writes change skip-navigation membership.</summary>
    public sealed class FootprintLink
    {
        /// <summary>Gets or sets the full Host dependency domain.</summary>
        public long DomainId { get; init; }

        /// <summary>Gets or sets the source principal.</summary>
        public long NodeId { get; init; }

        /// <summary>Gets or sets the target principal.</summary>
        public long TagId { get; init; }
    }

    /// <summary>Uses the exact source footprint without adding a second property or predicate compiler.</summary>
    public sealed class FootprintGraph : GraphAccess<long, long>;
}
