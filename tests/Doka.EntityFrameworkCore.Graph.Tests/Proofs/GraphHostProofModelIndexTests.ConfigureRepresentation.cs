namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofModelIndexTests
{
    private static void ConfigureRepresentation<T>(
        ModelBuilder model,
        string firstType,
        string secondType,
        string nodeType,
        bool reverse,
        bool globalProof = true
    )
        where T : notnull
    {
        ConfigureRepresentationTables<T>(model, firstType, secondType, nodeType);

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

            void A() => graph.Instances<RangeA<T>>(source => source.HasGraphKey(
                key,
                row => new
                {
                    Kind = (byte)0,
                    row.Id,
                }));

            void B() => graph.Instances<RangeB<T>>(source => source.HasGraphKey(
                key,
                row => new
                {
                    Kind = (byte)1,
                    row.Id,
                }));

            if (reverse)
            {
                B();
                A();
            }
            else
            {
                A();
                B();
            }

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
                    .ToTable("RepresentationProofs"));
            }
        });
    }

    private static void ConfigureRepresentationTables<T>(
        ModelBuilder model,
        string firstType,
        string secondType,
        string nodeType
    )
        where T : notnull
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<RangeA<T>>()
            .ToTable("RangeA")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<RangeA<T>>()
            .Property(row => row.Id)
            .HasColumnType(firstType)
            .ValueGeneratedNever();

        model
            .Entity<RangeB<T>>()
            .ToTable("RangeB")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<RangeB<T>>()
            .Property(row => row.Id)
            .HasColumnType(secondType)
            .ValueGeneratedNever();

        model
            .Entity<RangeNode<T>>()
            .ToTable("RangeNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<RangeNode<T>>()
            .Property(row => row.GraphId)
            .HasColumnType(nodeType)
            .IsRequired();
    }

    private sealed record ProofBoundaryFact(
        string Name,
        string[] Properties,
        Type[] Types,
        int? Length,
        string? StoreType
    );

    private sealed record OperationalFact(
        Type Logical,
        Type? PropertyProvider,
        Type? PropertyConverter,
        Type? NativeProvider,
        string StoreType
    );

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SplitDuplicate
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SplitMapped
    {
        public byte Kind { get; set; }
        public long Id { get; set; }
    }

    public readonly record struct CorrelatedKey(
        byte Kind,
        byte Flavor,
        long Id
    );

    public sealed class CorrelatedGraph : GraphAccess<CorrelatedKey, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CorrelatedA
    {
        public byte Flavor { get; set; }
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CorrelatedB
    {
        public byte Kind { get; set; }
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CorrelatedNode
    {
        public long Id { get; set; }
        public byte Kind { get; set; }
        public byte Flavor { get; set; }
        public long GraphId { get; set; }
    }

    public readonly record struct RangeKey<T>(
        byte Kind,
        T Id
    )
        where T : notnull;

    public sealed class RangeGraph<T> : GraphAccess<RangeKey<T>, long>
        where T : notnull;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RangeA<T>
        where T : notnull
    {
        public T Id { get; set; } = default!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RangeB<T>
        where T : notnull
    {
        public T Id { get; set; } = default!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RangeNode<T>
        where T : notnull
    {
        public long Id { get; set; }
        public byte Kind { get; set; }
        public T GraphId { get; set; } = default!;
    }

    public readonly record struct SplitScopeKey(
        byte Kind,
        long Id
    );

    public sealed class SplitGraph : GraphAccess<SplitScopeKey, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SplitScopeA
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SplitScopeB
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SplitNode
    {
        public long Id { get; set; }
        public byte Kind { get; set; }
        public long GraphId { get; set; }
    }

    public sealed class SelectedGraph : GraphAccess<Guid, Guid, Guid>
    {
        /// <summary>Compares complete bytes through an exact method also available to generated models.</summary>
        public static bool BytesEqual(
            byte[]? left,
            byte[]? right
        ) => StructuralComparisons.StructuralEqualityComparer.Equals(left, right);

        /// <summary>Hashes the complete bytes with the same structural equality contract.</summary>
        public static int BytesHash(
            byte[] value
        ) => StructuralComparisons.StructuralEqualityComparer.GetHashCode(value);
    }

    public sealed class UnselectedGraph : GraphAccess<Guid, Guid, Guid>;

    public sealed class ForeignGraph : GraphAccess<Guid, Guid, Guid>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ProofScope
    {
        public long StorageId { get; set; }
        public Guid PublicId { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ProofNode
    {
        public long StorageId { get; set; }
        public Guid GraphId { get; set; }
        public Guid PublicId { get; set; }
        public Guid Lifetime { get; set; }
        public byte[] Version { get; set; } = [];
        public string UnrelatedComputed { get; set; } = "";
        public ProofDetails? Details { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ProofDetails
    {
        public long StorageId { get; set; }
        public byte[] SharedVersion { get; set; } = [];
        public string Unrelated { get; set; } = "";
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ProofEdge
    {
        public long StorageId { get; set; }
        public Guid GraphId { get; set; }
        public Guid LogicalId { get; set; }
        public long FromStorageId { get; set; }
        public long ToStorageId { get; set; }
        public ProofNode Source { get; set; } = null!;
        public ProofNode Target { get; set; } = null!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class UnrelatedEntity
    {
        public long Id { get; set; }
    }
}
