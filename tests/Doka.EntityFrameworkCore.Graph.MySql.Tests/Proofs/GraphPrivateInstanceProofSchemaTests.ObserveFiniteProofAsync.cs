namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateInstanceProofSchemaTests
{
    private static async Task<FiniteProofObservation> ObserveFiniteProofAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        await using var query = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        // WHY: These observations also run inside an existing Host transaction. The
        // raw fixture reader must borrow that exact transaction rather than ignore it.
        query.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        query.CommandText = "SELECT `Id` FROM `RangeA`";
        var first = await query.ExecuteScalarAsync(cancellationToken) as string
            ?? throw new InvalidOperationException("The native finite source did not return its actual stored text.");

        query.CommandText = "SELECT `Id` FROM `RangeB`";
        var second = await query.ExecuteScalarAsync(cancellationToken) as string
            ?? throw new InvalidOperationException("The second native finite source did not return its stored text.");

        query.CommandText = "SELECT `GraphAddress1` FROM `RangeProofs` ORDER BY `GraphAddress0`";
        await using var valuesReader = await query.ExecuteReaderAsync(cancellationToken);
        List<string> values = [];

        while (await valuesReader.ReadAsync(cancellationToken))
        {
            values.Add(valuesReader.GetString(0));
        }

        // WHY: Close valuesReader before reusing the same native command/connection for query.CommandText = """;
        // delaying closure to lexical scope exit would leave a native reader active.
        // ReSharper disable once DisposeOnUsingVariable
        await valuesReader.DisposeAsync();
        query.CommandText = """
        SELECT (SELECT a.`Id` = b.`Id` FROM `RangeA` a CROSS
        JOIN `RangeB` b), (SELECT a.`GraphAddress1` = b.`GraphAddress1` FROM `RangeProofs` a CROSS
        JOIN `RangeProofs` b WHERE a.`GraphAddress0` = 0 AND b.`GraphAddress0` = 1)
        """;

        await using var comparison = await query.ExecuteReaderAsync(cancellationToken);
        await comparison.ReadAsync(cancellationToken);
        var sourceEquality = comparison.GetBoolean(0);
        var storedEquality = comparison.GetBoolean(1);

        // WHY: Close comparison before reusing the same native command/connection for query.CommandText = """;
        // delaying closure to lexical scope exit would leave a native reader active.
        // ReSharper disable once DisposeOnUsingVariable
        await comparison.DisposeAsync();
        query.CommandText = """
        SELECT DATA_TYPE, CHARACTER_MAXIMUM_LENGTH, COLLATION_NAME FROM information_schema.COLUMNS
        WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'RangeProofs' AND COLUMN_NAME = 'GraphAddress1'
        """;

        await using var column = await query.ExecuteReaderAsync(cancellationToken);

        if (!await column.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("The native catalog did not return the actual finite proof column.");
        }

        return new FiniteProofObservation(
            first,
            second,

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            values.ToArray(),
            sourceEquality,
            storedEquality,
            column.GetString(0),
            column.GetInt64(1),
            column.IsDBNull(2)
                ? null
                : column.GetString(2));
    }

    private static object ReadNativeValue(
        DbDataReader reader,
        Type modelType
    )
    {
        if (modelType == typeof(byte[]))
        {
            // WHY: The driver exposes some 16-byte columns as Guid under Binary16 transport.
            // GetBytes observes the actual column bytes without a Guid endian reinterpretation.
            var length = checked((int)reader.GetBytes(0, 0, null, 0, 0));
            var bytes = new byte[length];
            reader.GetBytes(0, 0, bytes, 0, length);

            return bytes;
        }

        return reader.GetValue(0);
    }

    private static void AssertError(
        Exception? failure,
        int expected
    )
    {
        if (expected == 0)
        {
            Assert.Null(failure);
        }
        else
        {
            Assert.Equal(
                expected,
                Assert.IsType<MySqlException>(failure)
                    .Number);
        }
    }

    private static void ConfigureDomain(
        ModelBuilder model,
        string variant
    )
    {
        ConfigureFamilyTables(model);
        ConfigureFamilyGraph(model, variant);
    }

    private static void ConfigureFamilyTables(
        ModelBuilder model
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<FamilyA>()
            .ToTable("FamilyA")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<FamilyB>()
            .ToTable("FamilyB")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<FamilyMapped>()
            .ToTable("FamilyMapped")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Kind,
                row.Flavor,
                row.Id,
            });

        model
            .Entity<FamilyNode>()
            .ToTable("FamilyNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);
    }

    // WHY: Longer than the 100-line guide value. Every HasGraphKey(key, row => new { ... }) projection must produce
    // the anonymous component type that GraphKey.Components inferred for key. That type cannot be named, so no
    // helper can declare it in a signature; splitting would require a separate key shape or named parts type and
    // would change the configured model.
    private static void ConfigureFamilyGraph(
        ModelBuilder model,
        string variant
    )
    {
        var key = GraphKey.Components(
            (FamilyKey value) => new
            {
                value.Kind,
                value.Flavor,
                value.Id,
            },
            parts => new FamilyKey(parts.Kind, parts.Flavor, parts.Id));

        model.HasGraph<FamilyGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<FamilyA>(source =>
            {
                if (variant is "mixed")
                {
                    source.HasGraphKey(
                        key,
                        row => new
                        {
                            Kind = (byte)0,
                            row.Flavor,
                            row.Id,
                        });
                }
                else if (variant is "correlated")
                {
                    source.HasGraphKey(
                        key,
                        row => new
                        {
                            Kind = (byte)0,
                            Flavor = (byte)1,
                            row.Id,
                        });
                }
                else
                {
                    source.HasGraphKey(
                        key,
                        row => new
                        {
                            Kind = (byte)0,
                            Flavor = (byte)0,
                            row.Id,
                        });
                }

                source.PrivateProofs(proof => proof
                    .Version()
                    .ToTable("LocalAProofs"));
            });

            graph.Instances<FamilyB>(source =>
            {
                if (variant is "mixed")
                {
                    source.HasGraphKey(
                        key,
                        row => new
                        {
                            row.Kind,
                            Flavor = (byte)0,
                            row.Id,
                        });
                }
                else
                {
                    source.HasGraphKey(
                        key,
                        row => new
                        {
                            Kind = (byte)1,
                            Flavor = (byte)0,
                            row.Id,
                        });
                }
            });

            if (variant is "allmapped")
            {
                graph.Instances<FamilyMapped>(source => source.HasGraphKey(
                    key,
                    row => new
                    {
                        row.Kind,
                        row.Flavor,
                        row.Id,
                    }));
            }

            graph.Nodes<FamilyNode>(source => source
                .HasGraphKey(
                    key,
                    row => new
                    {
                        row.Kind,
                        row.Flavor,
                        Id = row.GraphId,
                    })
                .HasNodeKey(row => row.Id));

            graph.PrivateInstanceProofs(proof => proof
                .Version()
                .ToTable("FamilyProofs"));
        });
    }

    private static void ConfigureRange<T>(
        ModelBuilder model,
        string first,
        string second,
        string joined,
        string collation = "utf8mb4_unicode_ci",
        bool globalProof = true
    )
        where T : notnull
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation(collation);

        model
            .Entity<RangeA<T>>()
            .ToTable("RangeA")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<RangeA<T>>()
            .Property(row => row.Id)
            .HasColumnType(first)
            .ValueGeneratedNever();

        model
            .Entity<RangeB<T>>()
            .ToTable("RangeB")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<RangeB<T>>()
            .Property(row => row.Id)
            .HasColumnType(second)
            .ValueGeneratedNever();

        model
            .Entity<RangeNode<T>>()
            .ToTable("RangeNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<RangeNode<T>>()
            .Property(row => row.GraphId)
            .HasColumnType(joined)
            .IsRequired();

        var key = GraphKey.Components(
            (RangeKey<T> value) => new
            {
                value.Kind,
                value.Id,
            },
            parts => new RangeKey<T>(parts.Kind, parts.Id));

        model.HasGraph<RangeGraph<T>>(graph =>
        {
            graph.IsDirected();
            graph.Instances<RangeA<T>>(source => source.HasGraphKey(
                key,
                row => new
                {
                    Kind = (byte)0,
                    row.Id,
                }));

            graph.Instances<RangeB<T>>(source => source.HasGraphKey(
                key,
                row => new
                {
                    Kind = (byte)1,
                    row.Id,
                }));

            graph.Nodes<RangeNode<T>>(source => source
                .HasGraphKey(
                    key,
                    row => new
                    {
                        row.Kind,
                        Id = row.GraphId,
                    })
                .HasNodeKey(row => row.Id));

            if (globalProof)
            {
                graph.PrivateInstanceProofs(proof => proof
                    .Version()
                    .ToTable("RangeProofs"));
            }
        });
    }

    private sealed record FiniteProofObservation(
        string FirstSource,
        string SecondSource,
        string[] Values,
        bool SourceEquality,
        bool StoredEquality,
        string DataType,
        long Capacity,
        string? Collation
    );

    public readonly record struct FamilyKey(
        byte Kind,
        byte Flavor,
        long Id
    );

    public sealed class FamilyGraph : GraphAccess<FamilyKey, long>;

    public sealed class FixedGraph : GraphAccess<long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FixedNode
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FamilyA
    {
        public byte Flavor { get; set; }
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FamilyB
    {
        public byte Kind { get; set; }
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FamilyMapped
    {
        public byte Kind { get; set; }
        public byte Flavor { get; set; }
        public long Id { get; set; }
    }
}
