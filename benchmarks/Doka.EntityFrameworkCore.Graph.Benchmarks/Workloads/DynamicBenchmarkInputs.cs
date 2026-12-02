namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

/// <summary>Shares deterministic topology inputs across pure and actual native V18 benchmarks.</summary>
internal static class DynamicBenchmarkInputs
{
    internal static StudyEdge[] Edges(
        string shape,
        int first
    )
    {
        List<StudyEdge> edges = [];
        long identity = 1;

        for (var node = first; node < 16; node++)
        {
            edges.Add(new StudyEdge(identity++, node, node + 1));

            if (shape is "diamonds" or "layers"
                && node + 2 <= 16)
            {
                edges.Add(new StudyEdge(identity++, node, node + 2));
            }

            if (shape == "layers"
                && node + 4 <= 16)
            {
                edges.Add(new StudyEdge(identity++, node, node + 4));
            }

            if (shape == "scc")
            {
                edges.Add(new StudyEdge(identity++, node + 1, node));
            }
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return edges.ToArray();
    }
}
