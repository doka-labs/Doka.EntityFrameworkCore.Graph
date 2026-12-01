namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains one duration form and the runtime FIFO obligation requested for its current data.</summary>
internal sealed class GraphDurationDeclaration
{
    internal GraphDurationDeclaration(
        string name
    )
    {
        Name = name;
    }

    internal string Name { get; }
    internal GraphDurationForm? Form { get; set; }
    internal TimeSpan? Constant { get; set; }
    internal LambdaExpression? Read { get; set; }
    internal GraphPropertySelection? Write { get; set; }
    internal bool RequireFifo { get; set; }
    internal List<GraphSourceDeclaration> Segments { get; private set; } = [];

    internal GraphDurationDeclaration Clone()
    {
        var copy = (GraphDurationDeclaration)MemberwiseClone();
        copy.Segments = Segments.ConvertAll(source => source.Clone());

        return copy;
    }
}
