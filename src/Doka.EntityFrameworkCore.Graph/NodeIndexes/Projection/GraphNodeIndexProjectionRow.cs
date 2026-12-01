namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Transfers native reference-match masks and their explicitly requested current projection.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class GraphNodeIndexProjectionRow<TProjection>
{
    internal GraphNodeIndexProjectionRow(
        int lowerMask,
        int upperMask,
        TProjection value
    )
    {
        LowerMask = lowerMask;
        UpperMask = upperMask;
        Value = value;
    }

    internal int LowerMask { get; }
    internal int UpperMask { get; }
    internal TProjection Value { get; }
}
