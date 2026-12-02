namespace Doka.EntityFrameworkCore.Graph.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class OwnerAliasWindow
{
    public long StorageId { get; set; }
    public Guid TenantId { get; set; }
    public Guid SourceId { get; set; }
    public EdgeKind FromKind { get; set; }
    public long FromLocalId { get; set; }
    public EdgeKind ToKind { get; set; }
    public long ToLocalId { get; set; }
    public EdgeKind WrongRoot { get; set; }
    public DateTime? FromUtc { get; set; }
    public DateTime? UntilUtc { get; set; }
}
