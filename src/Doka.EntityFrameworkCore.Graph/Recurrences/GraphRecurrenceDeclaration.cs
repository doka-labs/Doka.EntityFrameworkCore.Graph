namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains structured core recurrence construction and explicit clear and exception mappings.</summary>
internal sealed class GraphRecurrenceDeclaration
{
    internal GraphSelection? NodeKey { get; set; }
    internal GraphSelection? EdgeKey { get; set; }
    internal GraphSelection? RuleKey { get; set; }
    internal LambdaExpression? Read { get; set; }
    internal bool ClearDeleteRow { get; set; }
    internal List<GraphDataAssignment> ClearAssignments { get; private set; } = [];
    internal List<GraphSourceDeclaration> Exceptions { get; private set; } = [];

    internal GraphRecurrenceDeclaration Clone()
    {
        var copy = (GraphRecurrenceDeclaration)MemberwiseClone();
        copy.ClearAssignments = [.. ClearAssignments];
        copy.Exceptions = Exceptions.ConvertAll(source => source.Clone());

        return copy;
    }
}
