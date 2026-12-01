namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains explicit private proof components and table identity without initialization or data IO.</summary>
internal sealed class GraphPrivateProofDeclaration
{
    internal bool Version { get; set; }
    internal bool Incarnation { get; set; }
    internal string? TableName { get; set; }
    internal string? Schema { get; set; }
    internal GraphPrivateProofDeclaration Clone() => (GraphPrivateProofDeclaration)MemberwiseClone();
}
