namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Captures one explicit index population under its existing operation and native read view.</summary>
internal sealed class GraphNodeIndexPopulation<TGraphKey, TNodeKey> : IDisposable
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    private readonly GraphExecutionScope _execution;
    private long _retained;

    private GraphNodeIndexPopulation(
        GraphExecutionScope execution,
        List<GraphNodeIndexReadRow<TNodeKey>> rows
    )
    {
        _execution = execution;
        Rows = rows;
    }

    internal List<GraphNodeIndexReadRow<TNodeKey>> Rows { get; }

    /// <summary>Releases the temporary population ledger after ownership passes to a published generation.</summary>
    public void Dispose()
    {
        _execution.Release(_retained, GraphRetainedRole.Scratch);
        _retained = 0;
    }

    /// <summary>
    /// Reads detached canonical scalars once; ownership remains bounded by the enclosing search limits.
    /// </summary>
    internal static async ValueTask<GraphNodeIndexPopulation<TGraphKey, TNodeKey>> CaptureAsync(
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding,
        GraphRelationalReadSession session,
        CancellationToken cancellationToken
    )
    {
        var result = new GraphNodeIndexPopulation<TGraphKey, TNodeKey>(session.Execution, []);
        var identities = new HashSet<TNodeKey>(binding.NodeEquality(binding.Platform));

        try
        {
            // WHY: Source capture and enumerator demand use the same token without allocating a linked source.
            // ReSharper disable once RedundantWithCancellation
            await foreach (var row in GraphNodeIndexSourceReader
                .ReadAsync<TNodeKey>(
                    binding.Host,
                    binding.GraphInstance,
                    binding.Descriptor,
                    binding.Platform,
                    session,
                    cancellationToken)
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                session.Execution.Retain(2, GraphRetainedRole.Scratch);
                result._retained += 2;

                if (!identities.Add(row.Key))
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.InvalidRequest,
                        "A node index population contains the same complete node identity more than once.");
                }

                result.Rows.Add(row);
            }

            // WHY: Only the private row list survives capture. The duplicate detector has no further owner.
            result._retained -= identities.Count;
            session.Execution.Release(identities.Count, GraphRetainedRole.Scratch);

            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Constructs one immutable spatial generation without retaining Host entities or the input collection.
    /// </summary>
    internal GraphKdIndex<TGraphKey, TNodeKey> BuildKd(
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding,
        IComparer<NodeReference<TGraphKey, TNodeKey>> nodeOrder,
        CancellationToken cancellationToken
    )
    {
        _execution.Retain(Rows.Count, GraphRetainedRole.Scratch);

        try
        {
            var points = new GraphKdPoint<TGraphKey, TNodeKey>[Rows.Count];

            // WHY: Preserve the captured population while copying each owned coordinate segment into the compact tree.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < points.Length; index++)
            {
                _execution.Checkpoint(cancellationToken);
                var row = Rows[index];
                points[index] = new GraphKdPoint<TGraphKey, TNodeKey>(
                    new NodeReference<TGraphKey, TNodeKey>(binding.Graph, row.Key),
                    row.Coordinates);
            }

            return new GraphKdIndex<TGraphKey, TNodeKey>(
                binding.Descriptor.Dimensions,
                points,
                nodeOrder,
                NodeReference.CreateComparer(binding.GraphEquality(), binding.NodeEquality(binding.Platform)),
                _execution);
        }
        finally
        {
            _execution.Release(Rows.Count, GraphRetainedRole.Scratch);
        }
    }

    /// <summary>Constructs one private ordered generation before making any replacement visible to readers.</summary>
    internal GraphOrderedIndex<TGraphKey, TNodeKey, TSortKey> BuildOrdered<TSortKey>(
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding,
        IComparer<TSortKey> sortOrder,
        IComparer<NodeReference<TGraphKey, TNodeKey>> nodeOrder,
        CancellationToken cancellationToken
    )
    {
        var result = new GraphOrderedIndex<TGraphKey, TNodeKey, TSortKey>(
            binding.Graph,
            sortOrder,
            nodeOrder,
            NodeReference.CreateComparer(binding.GraphEquality(), binding.NodeEquality(binding.Platform)),
            binding.GraphEquality());

        // WHY: Each captured row supplies its original source-specific composite-key constructor.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < Rows.Count; index++)
        {
            _execution.AcquireTransition();
            var row = Rows[index];
            var key = binding.Descriptor.Sources[row.SourceOrdinal].SortKey
                ?? throw new GraphMappingException("An ordered index source has no captured sort-key mapping.");

            // WHY: A nullable scalar sort key is not a required node identity; its explicit null has no substitute.
            var sortKey = key.Compose is null && row.SortValues[0] is null
                ? default!
                : GraphRelationalProjection.Compose<TSortKey>(key, row.SortValues);

            result.Set(
                new NodeReference<TGraphKey, TNodeKey>(binding.Graph, row.Key),
                sortKey,
                cancellationToken);
        }

        return result;
    }
}
