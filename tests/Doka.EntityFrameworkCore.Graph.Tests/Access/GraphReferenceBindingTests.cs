namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphReferenceBindingTests
{
    internal static void ConfigureText(
        ModelBuilder model,
        bool declared,
        bool adjacency = false
    )
    {
        model
            .Entity<TextReferenceInstance>()
            .ToTable("ReferenceTextInstances")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<TextReferenceNode>()
            .ToTable("ReferenceTextNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<TextReferenceEdge>()
            .ToTable("ReferenceTextEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        Configure(
            model
                .Entity<TextReferenceInstance>()
                .Property(row => row.Id));

        Configure(
            model
                .Entity<TextReferenceNode>()
                .Property(row => row.GraphId));

        Configure(
            model
                .Entity<TextReferenceEdge>()
                .Property(row => row.GraphId));

        model.HasGraph<TextReferenceGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<TextReferenceInstance>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<TextReferenceNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<TextReferenceEdge>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));

            if (adjacency)
            {
                graph.Adjacency(storage => storage.ToTables("ReferenceTextAdj"));
            }
        });

        void Configure(
            PropertyBuilder<string> property
        )
        {
            property
                .HasMaxLength(32)
                .UseCollation("utf8mb4_unicode_ci");

            if (declared)
            {
                // WHY: This is the existing Host EF comparison declaration for the test's ASCII keys,
                // not an assertion that OrdinalIgnoreCase emulates arbitrary Unicode collations.
                property.Metadata.SetValueComparer(
                    new ValueComparer<string>(
                        (left, right) => StringComparer.OrdinalIgnoreCase.Equals(left, right),
                        value => StringComparer.OrdinalIgnoreCase.GetHashCode(value),
                        value => value));
            }
        }
    }

    /// <summary>Exercises selected channels with an arbitrary custom comparer rather than an EF built-in.</summary>
    internal static void ConfigureSelectedTextComparison(
        ModelBuilder model,
        string profile
    )
    {
        ConfigureText(model, false);
        var converted = profile is "inherited-converted-provider";

        if (converted)
        {
            ConfigureHexConversion(
                model
                    .Entity<TextReferenceInstance>()
                    .Property(row => row.Id));

            ConfigureHexConversion(
                model
                    .Entity<TextReferenceNode>()
                    .Property(row => row.GraphId));

            ConfigureHexConversion(
                model
                    .Entity<TextReferenceEdge>()
                    .Property(row => row.GraphId));
        }

        ConfigureSelectedComparer(
            model
                .Entity<TextReferenceInstance>()
                .Property(row => row.Id)
                .Metadata,
            profile,
            converted);

        if (profile is "inherited-model" or "inherited-provider" or "inherited-converted-provider")
        {
            model
                .Entity<TextReferenceNode>()
                .HasOne<TextReferenceInstance>()
                .WithMany()
                .HasForeignKey(row => row.GraphId);

            model
                .Entity<TextReferenceEdge>()
                .HasOne<TextReferenceInstance>()
                .WithMany()
                .HasForeignKey(row => row.GraphId);

            if (profile is "inherited-provider" or "inherited-converted-provider")
            {
                model
                    .Entity<TextReferenceNode>()
                    .Property(row => row.GraphId)
                    .Metadata
                    .SetValueComparer(ExactTextComparer());

                model
                    .Entity<TextReferenceEdge>()
                    .Property(row => row.GraphId)
                    .Metadata
                    .SetValueComparer(ExactTextComparer());
            }
        }
        else
        {
            ConfigureSelectedComparer(
                model
                    .Entity<TextReferenceNode>()
                    .Property(row => row.GraphId)
                    .Metadata,
                profile,
                converted);

            ConfigureSelectedComparer(
                model
                    .Entity<TextReferenceEdge>()
                    .Property(row => row.GraphId)
                    .Metadata,
                profile,
                converted);
        }
    }

    private static void ConfigureSelectedComparer(
        IMutableProperty property,
        string profile,
        bool converted
    )
    {
        if (converted)
        {
            property.SetValueComparer(ExactTextComparer());

            // WHY: EF emits Enumerable calls as extension syntax; C# 14 can rebind those to
            // Span methods. Exact Host methods preserve BCL structural semantics and binding
            // without teaching Graph's comparison proof to accept a different actual method.
            property.SetProviderValueComparer(
                new ValueComparer<byte[]>(
                    (left, right) => TextReferenceGraph.ProviderBytesEqual(left, right),
                    value => TextReferenceGraph.ProviderBytesHash(value),
                    value => (byte[])value.Clone()));

            return;
        }

        // WHY: The declared test domain uses trailing ASCII padding. TrimEnd is deliberately
        // a custom expression, so an EF built-in comparer cannot accidentally cover the test.
        var padding = new ValueComparer<string>(
            (left, right) => left == right || (left != null && right != null && left.TrimEnd() == right.TrimEnd()),
            value => value
                .TrimEnd()
                .GetHashCode(),
            value => value);

        var provider = profile is "provider" or "inherited-provider";
        property.SetValueComparer(
            provider
                ? ExactTextComparer()
                : padding);

        if (provider)
        {
            property.SetProviderValueComparer(padding);
        }
    }

    private static void ConfigureHexConversion(
        PropertyBuilder<string> property
    ) => property
        .HasConversion(value => Convert.FromHexString(value), value => Convert.ToHexString(value))
        .HasColumnType("varbinary(32)")
        .UseCollation(null);

    private static ValueComparer<string> ExactTextComparer() => new(
        (left, right) => left == right,
        value => value.GetHashCode(),
        value => value);

    private static GraphKeyDescriptor CaptureReferenceKey(
        IConventionProperty property
    )
    {
        var parameter = Expression.Parameter(property.DeclaringType.ClrType, "row");
        var read = Expression.Lambda(Expression.Property(parameter, property.Name), parameter);
        var key = new GraphBoundKey(typeof(string), [property], [Array.Empty<string>()], Read: read);

        return GraphModelCompiler.CaptureKey(key, null, referenceKey: true)!;
    }

    /// <summary>Declares a separate definition over the same host source types.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ForeignReferenceGraph : GraphAccess<Guid, long>;

    private sealed class ReferenceConversionSource
    {
        /// <summary>Supplies an actual user-defined conversion node for the proof-only negative control.</summary>
        public static implicit operator ReferenceConversionTarget(

            // WHY: A conversion operator takes its source; the test needs only the conversion node.
            // ReSharper disable once UnusedParameter.Local
            ReferenceConversionSource value
        ) => new();
    }

    private sealed class ReferenceConversionTarget;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ComparisonFirstPrincipal
    {
        public string Id { get; set; } = string.Empty;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ComparisonOtherPrincipal
    {
        public string Id { get; set; } = string.Empty;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ComparisonDependent
    {
        public long Id { get; set; }
        public string ScopeId { get; set; } = string.Empty;
    }

    /// <summary>Uses an ordinary Host string instance key with no Graph-specific comparer option.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TextReferenceGraph : GraphAccess<string, long>
    {
        /// <summary>Compares the complete provider bytes through an exact, generated-code-safe Host method.</summary>
        public static bool ProviderBytesEqual(
            byte[]? left,
            byte[]? right
        ) => StructuralComparisons.StructuralEqualityComparer.Equals(left, right);

        /// <summary>Hashes the same complete provider bytes used by the Host equality assertion.</summary>
        public static int ProviderBytesHash(
            byte[] value
        ) => StructuralComparisons.StructuralEqualityComparer.GetHashCode(value);
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TextReferenceInstance
    {
        public string Id { get; set; } = string.Empty;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TextReferenceNode
    {
        public long Id { get; set; }
        public string GraphId { get; set; } = string.Empty;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TextReferenceEdge
    {
        public long Id { get; set; }
        public string GraphId { get; set; } = string.Empty;
        public long FromId { get; set; }
        public long ToId { get; set; }
    }
}
