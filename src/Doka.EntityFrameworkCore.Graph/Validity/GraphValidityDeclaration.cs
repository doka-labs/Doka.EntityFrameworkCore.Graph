namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains one validity form and its independently mapped window and recurrence sources.</summary>
internal sealed class GraphValidityDeclaration
{
    internal bool IsMultiple { get; set; }
    internal GraphPropertySelection? Start { get; set; }
    internal GraphPropertySelection? End { get; set; }
    internal GraphPropertySelection? Presence { get; set; }
    internal List<GraphSourceDeclaration> Windows { get; private set; } = [];
    internal List<GraphSourceDeclaration> Recurrences { get; private set; } = [];

    internal GraphValidityDeclaration Clone()
    {
        var copy = (GraphValidityDeclaration)MemberwiseClone();
        copy.Windows = Windows.ConvertAll(source => source.Clone());
        copy.Recurrences = Recurrences.ConvertAll(source => source.Clone());

        return copy;
    }
}
