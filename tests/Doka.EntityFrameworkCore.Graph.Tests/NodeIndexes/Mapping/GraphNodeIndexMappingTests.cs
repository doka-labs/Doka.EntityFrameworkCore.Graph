namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Qualifies explicit index roles, private storage, and generated-model integrity.</summary>
public sealed partial class GraphNodeIndexMappingTests
{
    private static readonly string[] s_generationOrdinal = ["Generation", "Ordinal"];
    private static readonly string[] s_orderedLookup = ["Generation", "O0", "O1", "Ordinal"];

    /// <summary>Creates an ordinary model with both optional index families and real existing scalar sources.</summary>
    internal static void Configure(
        ModelBuilder model,
        GraphNodeIndexStorage storage,
        GraphNodeIndexVisibility visibility = GraphNodeIndexVisibility.Fixed
    )
    {
        MappingDefinitions.ConfigureBasic(model);
        var shape = GraphKey.Components(
            (CompositeSortKey key) => new
            {
                key.Rank,
                key.Tenant,
            },
            parts => new CompositeSortKey(parts.Rank, parts.Tenant));

        model.HasGraph<BasicGraph>(graph => graph.Nodes<BasicNode>(node => node
            .HasKdIndex(
                "spatial",
                index => index
                    .UseStorage(storage)
                    .WithVisibility(visibility)
                    .Axis(row => row.Rank)
                    .Axis(row => row.TenantId)
                    .Where(row => row.IsActive))
            .HasOrderedIndex<CompositeSortKey>(
                "ordered",
                index => index
                    .UseStorage(storage)
                    .WithVisibility(visibility)
                    .Key(
                        shape,
                        row => new
                        {
                            row.Rank,
                            Tenant = row.TenantId,
                        }))));
    }

    private static Dictionary<string, string> Generate(
        MappingContext context,
        ServiceProvider services
    )
    {
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(MappingContext),
            ModelNamespace = "GraphAcceptance.NodeIndexes",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        return services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(
                context.GetService<IDesignTimeModel>()
                    .Model,
                options)
            .ToDictionary(file => file.Path, file => file.Code);
    }

    private static IModel ReadModel(
        Assembly assembly
    )
    {
        var type = assembly
            .GetTypes()
            .Single(candidate => typeof(IModel).IsAssignableFrom(candidate)
                && candidate.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

        return (IModel)type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
    }

    /// <summary>Supplies a custom sort-key type not otherwise reachable from the GraphAccess key domain.</summary>
    public readonly record struct CompositeSortKey
    {
        /// <summary>Creates the explicitly composed sort key.</summary>
        public CompositeSortKey(
            int rank,
            long tenant
        )
        {
            Rank = rank;
            Tenant = tenant;
        }

        /// <summary>Gets the first ordered component.</summary>
        public int Rank { get; }

        /// <summary>Gets the second ordered component.</summary>
        public long Tenant { get; }
    }
}
