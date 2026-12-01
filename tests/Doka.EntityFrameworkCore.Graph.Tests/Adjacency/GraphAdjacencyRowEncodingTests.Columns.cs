namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphAdjacencyRowEncodingTests
{
    private sealed class Columns
    {
        private readonly GraphKeyDescriptor _key;
        private readonly IEntityType _metadata;
        private readonly StoreObjectIdentifier _table = StoreObjectIdentifier.Table("Principals");

        internal Columns()
        {
            var model = new ModelBuilder();
            var entity = model.Entity("Coordinates");
            string[] names =
            [
                "A", "B", "S0", "L0", "L1", "W0", "W1", "Source", "Original", "Kind",
                "Orientation", "FromNode", "ToNode", "FromA", "FromB", "ToA", "ToB",
            ];

            foreach (var name in names)
            {
                var type = name switch
                {
                    "Kind" or "Orientation" => typeof(byte),
                    "Source" => typeof(int),
                    "Original" or "FromNode" or "ToNode" => typeof(ulong),
                    _ => typeof(long),
                };

                entity.Property(type, name);
            }

            _metadata = (IEntityType)entity.Metadata;
            _key = new GraphKeyDescriptor(
                typeof((long, long)),
                [D(P("A")), D(P("B"))],
                null,
                null,
                null,
                canonicalPaths: [s_namesItem1, s_namesItem2]);
        }

        internal IProperty P(
            string name
        ) => _metadata.FindProperty(name)!;

        private static GraphPropertyDescriptor D(
            IProperty property
        ) => new(property, []);

        internal GraphAdjacencyOriginalDescriptor Original(
            IReadOnlyList<IProperty> witness
        ) => new(
            4,
            ["original"],
            _table,
            [],
            [],
            [],
            [D(P("A")), D(P("B"))],
            witness
                .Select(D)
                .ToArray());

        internal GraphAdjacencyEndpointWitnessDescriptor Endpoint(
            GraphAdjacencyEndpointSide side,
            bool completeAnchor = false
        )
        {
            var prefix = side is GraphAdjacencyEndpointSide.From
                ? "From"
                : "To";

            return new GraphAdjacencyEndpointWitnessDescriptor(
                1,
                "node",
                _metadata.Name,
                _table,
                _key,
                completeAnchor
                    ? [D(P("A")), D(P("B"))]
                    : [D(P("A"))],
                completeAnchor
                    ? [D(P(prefix + "A")), D(P(prefix + "B"))]
                    : [D(P(prefix + "A"))],
                [D(P(prefix + "A")), D(P(prefix + "B"))],
                null,
                side);
        }
    }
}
