namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Supplies a named edge identity and its independent structure.</summary>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
/// <typeparam name="TEdgeKey">The complete edge key.</typeparam>
/// <param name="Key">The explicit edge identity.</param>
/// <param name="Structure">The claimed edge structure.</param>
[PublicAPI]
public sealed record NamedEdgeInput<TNodeKey, TEdgeKey>(
    TEdgeKey Key,
    EdgeInput<TNodeKey> Structure
)
    where TNodeKey : notnull
    where TEdgeKey : notnull;

/// <summary>Retains optional typed creation data separately from structural input.</summary>
/// <typeparam name="TInput">The structural input type.</typeparam>
/// <typeparam name="TData">The mapped data type.</typeparam>
/// <param name="Input">The structural input.</param>
/// <param name="Data">Explicit data presence, including nullable null and default values.</param>
[PublicAPI]
public sealed record GraphDataInput<TInput, TData>(
    TInput Input,
    GraphValue<TData> Data = default
);

/// <summary>Retains caller correlation with one exact independent creation input.</summary>
/// <typeparam name="TInput">The structural input type.</typeparam>
/// <typeparam name="TCorrelation">The caller correlation type.</typeparam>
/// <param name="Correlation">The exact caller correlation.</param>
/// <param name="Input">The associated creation input.</param>
[PublicAPI]
public sealed record CorrelatedEdgeInput<TInput, TCorrelation>(
    TCorrelation Correlation,
    TInput Input
)
    where TCorrelation : notnull;

/// <summary>Counts exact named input outcomes under one atomic boundary.</summary>
/// <param name="Added">The number of newly added identities.</param>
/// <param name="AlreadyPresent">The number of matching existing identities.</param>
[PublicAPI]
public sealed record GraphAddBatchReceipt(
    long Added,
    long AlreadyPresent
);

/// <summary>Counts newly created independent originals.</summary>
/// <param name="Created">The number of exact native creations.</param>
[PublicAPI]
public sealed record GraphCreateBatchReceipt(long Created);

/// <summary>Describes an atomic finite source without executing or enumerating it.</summary>
/// <typeparam name="TReceipt">The operation's exact receipt.</typeparam>
[PublicAPI]
public class GraphBulkMutation<TReceipt>
{
    private readonly Func<CancellationToken, Task<TReceipt>> _execute;
    private readonly Func<GraphSupport> _inspect;

    internal GraphBulkMutation(
        Func<CancellationToken, Task<TReceipt>> execute,
        Func<GraphSupport> inspect
    )
    {
        _execute = execute;
        _inspect = inspect;
    }

    /// <summary>Executes the finite source once within the original Host work unit.</summary>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The exact operation receipt after complete source disposal and mutation validation.</returns>
    public Task<TReceipt> ExecuteAsync(
        CancellationToken cancellationToken
    ) => _execute(cancellationToken);

    /// <summary>Inspects the source/provider combination without enumerating input.</summary>
    /// <returns>The complete metadata qualification.</returns>
    public GraphSupport InspectSupport() => _inspect();
}

/// <summary>Associates one caller correlation with its exact native returned edge reference.</summary>
/// <typeparam name="TGraphKey">The graph-instance key.</typeparam>
/// <typeparam name="TNodeKey">The node key.</typeparam>
/// <typeparam name="TEdgeKey">The edge key.</typeparam>
/// <typeparam name="TCorrelation">The caller correlation.</typeparam>
/// <param name="Correlation">The caller correlation retained with this input.</param>
/// <param name="Edge">The actual newly created original.</param>
[PublicAPI]
public sealed record GraphCreatedEdge<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>(
    TCorrelation Correlation,
    EdgeReference<TGraphKey, TNodeKey, TEdgeKey> Edge
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCorrelation : notnull;

/// <summary>Separates ordinary bulk execution from requested correlated-reference publication.</summary>
/// <typeparam name="TGraphKey">The graph-instance key.</typeparam>
/// <typeparam name="TNodeKey">The node key.</typeparam>
/// <typeparam name="TEdgeKey">The edge key.</typeparam>
/// <typeparam name="TCorrelation">The caller correlation.</typeparam>
[PublicAPI]
public sealed class GraphCreatedEdgesOperation<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>
    : GraphBulkMutation<GraphCreateBatchReceipt>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCorrelation : notnull
{
    private readonly Func<GraphSupport> _inspectReferences;

    private readonly Func<Func<GraphEffectSet<GraphCreatedEdge<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>>,
        CancellationToken, Task>, CancellationToken, Task<GraphCreateBatchReceipt>> _references;

    internal GraphCreatedEdgesOperation(
        Func<CancellationToken, Task<GraphCreateBatchReceipt>> execute,
        Func<GraphSupport> inspect,
        Func<Func<GraphEffectSet<GraphCreatedEdge<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>>,
            CancellationToken, Task>, CancellationToken, Task<GraphCreateBatchReceipt>> references,
        Func<GraphSupport> inspectReferences
    ) : base(execute, inspect)
    {
        _references = references;
        _inspectReferences = inspectReferences;
    }

    /// <summary>Inspects exact generated-reference publication separately from ordinary execution.</summary>
    /// <returns>The complete correlation and native generation qualification.</returns>
    public GraphSupport InspectReferencesSupport() => _inspectReferences();

    /// <summary>Executes creation and hands exact correlated references to an awaited work-scope callback.</summary>
    /// <param name="consume">Consumes borrowed references before their handing scope ends.</param>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The exact number of created originals.</returns>
    public Task<GraphCreateBatchReceipt> ExecuteWithReferencesAsync(
        Func<GraphEffectSet<GraphCreatedEdge<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>>,
            CancellationToken, Task> consume,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(consume);

        return _references(consume, cancellationToken);
    }
}

internal readonly struct GraphNoData;

internal sealed record GraphBulkInput<TNodeKey, TEdgeKey, TData, TCorrelation>(
    GraphValue<TEdgeKey> Key,
    EdgeInput<TNodeKey> Structure,
    GraphValue<TData> Data,

    // WHY: GraphMutationInputLayout reads this member inside the normalizer expression tree.
    // ReSharper disable once NotAccessedPositionalProperty.Global
    TCorrelation Correlation
)
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCorrelation : notnull
{
    /// <summary>Gets the source node key carrier, created once for every engine call of this input.</summary>
    internal GraphSourceKey<TNodeKey> SourceCarrier => field ??= GraphSourceKey.Of(Structure.Source);

    /// <summary>Gets the target node key carrier, created once for every engine call of this input.</summary>
    internal GraphSourceKey<TNodeKey> TargetCarrier => field ??= GraphSourceKey.Of(Structure.Target);
}

internal sealed record GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
    GraphMutationBinding<TGraphKey> Binding,
    IEnumerable<TInput>? Source,
    IAsyncEnumerable<TInput>? AsyncSource,
    IQueryable<TInput>? Query,
    Expression<Func<TInput, GraphBulkInput<TNodeKey, TEdgeKey, TData, TCorrelation>>> Normalize,
    GraphData<TData>? Mapping,
    bool Named
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCorrelation : notnull;
