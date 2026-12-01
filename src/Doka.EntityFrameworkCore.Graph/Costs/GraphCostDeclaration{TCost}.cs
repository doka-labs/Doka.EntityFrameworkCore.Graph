namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Checks exact numeric construction through the selected handle's value type.</summary>
internal sealed class GraphCostDeclaration<TCost> : GraphCostDeclaration
    where TCost : struct
{
    internal GraphCostDeclaration(
        string name,
        bool isSigned
    ) : base(name, typeof(TCost), isSigned) { }
}
