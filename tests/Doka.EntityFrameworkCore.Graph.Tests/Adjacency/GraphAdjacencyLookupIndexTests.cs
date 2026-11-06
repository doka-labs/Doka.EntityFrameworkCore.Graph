using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks complete named-original endpoint lookups under the actual provider width policy.</summary>
public sealed class GraphAdjacencyLookupIndexTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly string[] s_namesS0GenerationL0KindOrientation =
    [
        "S0", "Generation", "L0", "Kind", "Orientation",
    ];

    /// <summary>
    /// Retains the reference layout when individually valid endpoint and original keys cannot combine.
    /// </summary>
    [Theory]
    [InlineData(64, true)]
    [InlineData(400, false)]
    public void NamedEndpointIndexAdmitsTheCompleteTupleOrRetainsItsExistingWideReference(
        int originalLength,
        bool combined
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, originalLength));

        // Act
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var descriptor = GraphModelMapping.Get(design, typeof(LookupGraph));
        var table = descriptor.Adjacency!.Tables.Single(role => role.Role is GraphAdjacencyTableRole.MultiArc);
        var arc = design.FindEntityType(table.EntityName)!;
        var lookups = arc
            .GetIndexes()
            .Where(index => index.Properties.Count >= 5
                && index.Properties[0].Name == "S0"
                && index.Properties[1].Name is "F0" or "T0")
            .ToArray();

        var migration = context
            .GetService<IMigrationsModelDiffer>()
            .GetDifferences(null, design.GetRelationalModel());

        var emitted = migration
            .OfType<CreateIndexOperation>()
            .Where(operation => operation.Table == table.TableName
                && operation.Columns.Length >= 5
                && operation.Columns[0] == "S0"
                && operation.Columns[1] is "F0" or "T0")
            .ToArray();

        // Assert
        var outgoing = combined
            ? new[]
            {
                "S0",
                "F0",
                "Generation",
                "L0",
                "Kind",
                "T0",
            }
            : ["S0", "F0", "Generation", "Kind", "T0"];

        var incoming = combined
            ? new[]
            {
                "S0",
                "T0",
                "Generation",
                "L0",
                "Kind",
                "F0",
            }
            : ["S0", "T0", "Generation", "Kind", "F0"];

        Assert.Equal(2, lookups.Length);
        Assert.Contains(
            lookups,
            index => index
                .Properties
                .Select(property => property.Name)
                .SequenceEqual(outgoing));

        Assert.Contains(
            lookups,
            index => index
                .Properties
                .Select(property => property.Name)
                .SequenceEqual(incoming));

        Assert.Equal(2, emitted.Length);
        Assert.Contains(emitted, operation => operation.Columns.SequenceEqual(outgoing));
        Assert.Contains(emitted, operation => operation.Columns.SequenceEqual(incoming));
        Assert.Equal(
            s_namesS0GenerationL0KindOrientation,
            arc.FindPrimaryKey()!.Properties.Select(property => property.Name));

        Assert.Equal(originalLength, arc.FindProperty("L0")!.GetMaxLength());
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static void Configure(
        ModelBuilder model,
        int originalLength
    )
    {
        model
            .Entity<LookupScope>()
            .ToTable("LookupScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<LookupNode>()
            .ToTable("LookupNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<LookupNode>()
            .Property(row => row.Id)
            .HasMaxLength(200)
            .HasColumnType("varchar(200)")
            .UseCollation("utf8mb4_unicode_ci");

        var edge = model
            .Entity<LookupEdge>()
            .ToTable("LookupEdges")
            .UseStorageEngine("InnoDB");

        edge.HasKey(row => new
        {
            row.GraphId,
            row.Id,
        });

        edge
            .Property(row => row.Id)
            .HasMaxLength(originalLength)
            .HasColumnType(
                "varchar("
                + originalLength.ToString(CultureInfo.InvariantCulture)
                + ")")
            .UseCollation("utf8mb4_unicode_ci");

        edge
            .Property(row => row.Source)
            .HasMaxLength(200)
            .HasColumnType("varchar(200)")
            .UseCollation("utf8mb4_unicode_ci");

        edge
            .Property(row => row.Target)
            .HasMaxLength(200)
            .HasColumnType("varchar(200)")
            .UseCollation("utf8mb4_unicode_ci");

        model.HasGraph<LookupGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<LookupScope>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<LookupNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<LookupEdge>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.Source)
                .HasTarget(row => row.Target));

            graph.Adjacency(storage => storage.ToTables("LookupAdj"));
        });
    }

    private sealed class LookupGraph : GraphAccess<long, string, string> { }

    private sealed class LookupScope
    {
        public long Id { get; set; }
    }

    private sealed class LookupNode
    {
        public long GraphId { get; set; }
        public string Id { get; set; } = string.Empty;
    }

    private sealed class LookupEdge
    {
        public long GraphId { get; set; }
        public string Id { get; set; } = string.Empty;
        public string Source { get; set; } = string.Empty;
        public string Target { get; set; } = string.Empty;
    }
}
