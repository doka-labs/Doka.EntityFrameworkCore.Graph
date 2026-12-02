namespace Doka.Graph.Testing;

internal sealed class GraphOwnerWitnessOriginal
{
    public long StorageId { get; set; }
    public long GraphId { get; set; }
    public long LogicalId { get; set; }
    public long Source { get; set; }
    public long Target { get; set; }
    public bool Enabled { get; set; } = true;
}
