namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains a typed explicitly selected constant for a mapped destination.</summary>
internal sealed record GraphConstantDataAssignment<TValue> : GraphDataAssignment
{
    internal GraphConstantDataAssignment(
        GraphPropertySelection destination,
        TValue value
    ) : base(destination, null, false, new GraphConstantDeclaration<TValue>(value)) { }
}
