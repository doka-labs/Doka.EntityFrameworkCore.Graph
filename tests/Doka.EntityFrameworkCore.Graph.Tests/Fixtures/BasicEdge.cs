namespace Doka.EntityFrameworkCore.Graph.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class BasicEdge
{
    public long StorageId { get; set; }
    public Guid GraphId { get; set; }
    public long FromId { get; set; }
    public long ToId { get; set; }
    public EdgeKind Kind { get; set; }
    public string? Note { get; set; }
    public byte[]? BinaryPayload { get; set; }
}
