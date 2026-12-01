namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains node identity, entity projection, ordering and temporal role declarations.</summary>
internal sealed class GraphNodeDeclaration
{
    internal GraphSelection? Key { get; set; }
    internal List<GraphEntityProjectionDeclaration> Projections { get; private set; } = [];
    internal List<GraphOrderDeclaration> Order { get; private set; } = [];
    internal GraphValidityDeclaration? Validity { get; set; }
    internal LambdaExpression? MinimumTransfer { get; set; }
    internal LambdaExpression? MaximumWait { get; set; }
    internal List<GraphNodeIndexDeclaration>? Indexes { get; set; }

    internal GraphNodeDeclaration Clone()
    {
        var copy = (GraphNodeDeclaration)MemberwiseClone();
        copy.Projections = [.. Projections];
        copy.Order = [.. Order];
        copy.Validity = Validity?.Clone();
        copy.Indexes = Indexes?.ConvertAll(index => index.Clone());

        return copy;
    }
}
