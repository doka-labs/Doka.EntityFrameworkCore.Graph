namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Preserves the canonical type and typed value of an explicitly fixed instance.</summary>
internal abstract record GraphFixedInstanceDeclaration(Type KeyType)
{
    internal abstract GraphInstanceKey Instance { get; }
}
