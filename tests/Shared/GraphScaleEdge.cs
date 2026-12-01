namespace Doka.Graph.Testing;

internal sealed class GraphScaleEdge
{
    public long GraphId { get; set; }
    public long Id { get; set; }
    public long Source { get; set; }
    public long Target { get; set; }
    public string Payload { get; set; } = "seed";
}
