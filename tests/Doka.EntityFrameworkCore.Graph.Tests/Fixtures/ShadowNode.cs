namespace Doka.EntityFrameworkCore.Graph.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ShadowNode
{
    // WHY: EF maps this field by its name; an auto-property would turn that role into shadow state.
    private long _nodeCode;

    public long StorageId { get; set; }
    public long DebugCode => _nodeCode;

    public void SetCode(
        long value
    ) => _nodeCode = value;
}
