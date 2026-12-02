namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains named data assignments for model write-plan qualification.</summary>
internal abstract class GraphDataDeclaration
{
    protected GraphDataDeclaration(
        string name,
        Type dataType
    )
    {
        Name = name;
        DataType = dataType;
    }

    internal string Name { get; }
    internal Type DataType { get; }
    internal List<GraphDataAssignment> Assignments { get; private set; } = [];

    internal GraphDataDeclaration Clone()
    {
        var copy = (GraphDataDeclaration)MemberwiseClone();
        copy.Assignments = [.. Assignments];

        return copy;
    }

    internal void Add(
        GraphDataAssignment assignment
    )
    {
        var existing = Assignments.Find(item => item.Destination.EquivalentTo(assignment.Destination));

        if (existing is not null)
        {
            if (existing.IsOptional != assignment.IsOptional
                || !GraphDeclarationMerge.Equivalent(existing.Input, assignment.Input)
                || !Equals(existing.Constant, assignment.Constant))
            {
                throw new InvalidOperationException("A data destination cannot select conflicting assignments.");
            }

            return;
        }

        Assignments.Add(assignment);
    }
}
