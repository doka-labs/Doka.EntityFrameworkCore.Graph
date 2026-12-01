namespace Doka.EntityFrameworkCore.Graph.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class TextEdge
{
    public long StorageId { get; set; }
    public string FromId { get; set; } = string.Empty;
    public string ToId { get; set; } = string.Empty;
}
