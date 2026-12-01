namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains exact cost read and write roles independently.</summary>
internal abstract class GraphCostDeclaration
{
    protected GraphCostDeclaration(
        string name,
        Type costType,
        bool isSigned
    )
    {
        Name = name;
        CostType = costType;
        IsSigned = isSigned;
    }

    internal string Name { get; }
    internal Type CostType { get; }
    internal bool IsSigned { get; }
    internal LambdaExpression? Read { get; set; }
    internal GraphConstantDeclaration? Constant { get; set; }
    internal GraphPropertySelection? Write { get; set; }
    internal GraphCostDeclaration Clone() => (GraphCostDeclaration)MemberwiseClone();
}
