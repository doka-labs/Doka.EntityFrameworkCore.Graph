namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphMutationQualificationTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly string[] s_namesUnrestrictedMutationScopeRequiredNativeHostTransactionRequired =
    [
        "UnrestrictedMutationScopeRequired", "NativeHostTransactionRequired",
    ];

    private static void ConfigureForeignDefinition(
        ModelBuilder model
    )
    {
        MappingDefinitions.ConfigureBasic(model);
        model.HasGraph<ForeignMutationGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<BasicScope>(row => row.HasGraphKey(value => value.Id));
            graph.Nodes<BasicNode>(row => row
                .HasGraphKey(value => value.GraphId)
                .HasNodeKey(value => value.Id));

            graph.Edges<BasicEdge>(row => row
                .HasGraphKey(value => value.GraphId)
                .HasSource(value => value.FromId)
                .HasTarget(value => value.ToId));
        });
    }

    private static void ConfigureMixed(
        ModelBuilder model
    )
    {
        MappingDefinitions.ConfigureBasicHost(model);
        model.HasGraph<MixedGraph>(graph =>
        {
            graph.IsMixed();
            graph.Instances<BasicScope>(row => row.HasGraphKey(value => value.Id));
            graph.Nodes<BasicNode>(row => row
                .HasGraphKey(value => value.GraphId)
                .HasNodeKey(value => value.Id));

            graph.Edges<BasicEdge>(row => row
                .HasGraphKey(value => value.GraphId)
                .HasSource(value => value.FromId)
                .HasTarget(value => value.ToId)
                .HasKind(value => value.Kind));
        });
    }

    private static GraphReference<Guid> OtherStoreReference(
        MappingContext context
    )
    {
        var original = context.Database.GetConnectionString();
        context.Database.SetConnectionString("Server=127.0.0.1;Database=AnotherGraph;UserID=offline;");

        try
        {
            return context
                .Graph<BasicGraph>()
                .InGraph(Guid.Empty)
                .Reference;
        }
        finally
        {
            context.Database.SetConnectionString(original);
        }
    }

    private static void ConfigureCountingComparison(
        ModelBuilder model
    )
    {
        GraphReferenceBindingTests.ConfigureText(model, false);
        Configure(
            model
                .Entity<GraphReferenceBindingTests.TextReferenceInstance>()
                .Property(row => row.Id));

        Configure(
            model
                .Entity<GraphReferenceBindingTests.TextReferenceNode>()
                .Property(row => row.GraphId));

        Configure(
            model
                .Entity<GraphReferenceBindingTests.TextReferenceEdge>()
                .Property(row => row.GraphId));

        model.HasGraph<CountingReferenceGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<GraphReferenceBindingTests.TextReferenceInstance>(source =>
                source.HasGraphKey(row => row.Id));

            graph.Nodes<GraphReferenceBindingTests.TextReferenceNode>(source =>
                source
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id));

            graph.Edges<GraphReferenceBindingTests.TextReferenceEdge>(source =>
                source
                    .HasGraphKey(row => row.GraphId)
                    .HasSource(row => row.FromId)
                    .HasTarget(row => row.ToId));
        });

        static void Configure(
            PropertyBuilder<string> property
        ) => property.Metadata.SetValueComparer(
            new ValueComparer<string>(
                (left, right) => CountingReferenceGraph.Compare(left, right),
                value => StringComparer.OrdinalIgnoreCase.GetHashCode(value),
                value => value));
    }

    /// <summary>Provides observable callbacks solely to detect accidental execution during metadata inquiry.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CountingReferenceGraph : GraphAccess<string, long>
    {
        internal static int Comparisons;

        public static bool Compare(
            string? left,
            string? right
        )
        {
            Comparisons++;

            return StringComparer.OrdinalIgnoreCase.Equals(left, right);
        }
    }

    /// <summary>Provides an independent definition over the same host rows for reference-boundary tests.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ForeignMutationGraph : GraphAccess<Guid, long>;
}
