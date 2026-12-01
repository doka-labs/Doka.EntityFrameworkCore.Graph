namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Lets model compilation inspect a closed scalar constant without weakening public construction.</summary>
internal abstract record GraphConstantDeclaration(Type ValueType)
{
    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    internal abstract object? UntypedValue { get; }
}
