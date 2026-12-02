namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Constrains original candidates through the actual covered native adjacency generation.</summary>
internal sealed partial class GraphRelationalAdjacencyRead<TGraphKey, TNodeKey, TEdgeKey> : GraphRelationalSetAdjacency
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphAdjacencyDescriptor _adjacency;
    private readonly GraphRelationalReadSession _session;
    private readonly GraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey> _source;
    private ulong _generation;

    private GraphRelationalAdjacencyRead(
        GraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
        GraphRelationalReadSession session,
        ulong generation
    )
    {
        _source = source;
        _session = session;
        _adjacency = source.Request.Binding.Descriptor.Adjacency!;
        _generation = generation;
    }

    /// <summary>Checks real scope and complete shape evidence before using derived candidates.</summary>
    internal static async ValueTask<GraphRelationalAdjacencyRead<TGraphKey, TNodeKey, TEdgeKey>> OpenAsync(
        GraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
        GraphRelationalReadSession session,
        CancellationToken cancellationToken
    )
    {
        var adjacency = source.Request.Binding.Descriptor.Adjacency
            ?? throw Invalid("Adjacency reading requires an explicitly configured layout.");

        var model = source.Request.Binding.Context.Model;
        var consumed = adjacency
            .Tables
            .Select(table => model.FindEntityType(table.EntityName)
                ?? throw Invalid("A captured adjacency role is absent from the current model."))
            .ToArray();

        await session
            .RequireReadViewAsync(consumed, cancellationToken)
            .ConfigureAwait(false);

        var shape = GraphRelationalAdjacencyShape.For(
            adjacency.StorageShape
            ?? throw Invalid("The captured adjacency layout has no complete storage shape."));

        var reader = new GraphRelationalAdjacencyRead<TGraphKey, TNodeKey, TEdgeKey>(source, session, 0);
        var joined = reader.ActiveGenerationQuery(shape);

        // WHY: The native join binds publication and complete generation evidence in one bounded
        // statement. The private owner is published only after that same-view observation succeeds.
        using var rows = await GraphRelationalRows<ActiveGeneration>
            .ReadAsync(
                joined,
                session.Execution,
                2,
                cancellationToken)
            .ConfigureAwait(false);

        session.Validate(session.Execution, cancellationToken);

        var generation = RequireActiveGeneration(rows, shape);

        reader._generation = generation;

        return reader;
    }

    private IEntityType Metadata(
        GraphAdjacencyTableRole role
    ) => _session.Context.Model.FindEntityType(
            _adjacency.Tables.Single(table => table.Role == role)
                .EntityName)
        ?? throw Invalid("A selected adjacency role disappeared from the actual model.");

    private Expression Value(
        Expression row,
        GraphAdjacencyTableRole role,
        string name
    ) => GraphRelationalProjection.Property(
        row,
        Metadata(role)
            .FindProperty(name)
        ?? throw Invalid("A selected adjacency coordinate disappeared from the actual model."));

    private static GraphQueryException Invalid(
        string message
    ) => new(GraphQueryFailureReason.QualificationUndetermined, message);
}
