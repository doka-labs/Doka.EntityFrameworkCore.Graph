namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains an actual constant and its declared nullable type.</summary>
internal sealed record GraphConstantDeclaration<TValue>(TValue Value) : GraphConstantDeclaration(typeof(TValue))
{
    internal override object? UntypedValue => Value;
}
