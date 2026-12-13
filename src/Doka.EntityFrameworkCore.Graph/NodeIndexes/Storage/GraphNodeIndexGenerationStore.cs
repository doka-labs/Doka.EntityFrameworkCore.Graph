namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Uses real typed EF tables while borrowing the caller's native session and mutation boundary.</summary>
/// <typeparam name="TNodeKey">The complete canonical node key type.</typeparam>
/// <remarks>
/// The caller protects the graph/index domain and owns transaction, publication and reader retention.
/// This store never saves tracked Host entries, commits, retries, or deletes generations implicitly.
/// </remarks>
internal sealed partial class GraphNodeIndexGenerationStore<TNodeKey>
    where TNodeKey : notnull
{
    private readonly GraphBinding _binding;

    private readonly GraphRelationalMutationTable _generations;

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private readonly object?[] _graphValues;
    private readonly GraphRelationalMutationTable _header;
    private readonly GraphNodeIndexDescriptor _index;
    private readonly GraphRelationalMutationTable _nodes;
    private readonly GraphRelationalReadSession _session;
    private readonly GraphSourceDescriptor[] _sources;
    private readonly GraphNodeIndexTables _tables;
    private bool _readQualified;

    internal GraphNodeIndexGenerationStore(
        GraphBinding binding,
        GraphNodeIndexDescriptor index,
        GraphInstanceKey graphKey,
        GraphRelationalReadSession session
    )
    {
        _binding = binding;
        _index = index;
        _session = session;
        _tables = index.Tables ?? throw Invalid("The selected index has no database storage mapping.");

        if (!ReferenceEquals(binding.Context, session.Context)
            || binding.Descriptor.NodeKeyType != typeof(TNodeKey)
            || !binding.Descriptor.NodeIndexes.Contains(index))
        {
            throw Invalid("Index storage requires its bound descriptor, context and canonical key type.");
        }

        if (binding.Descriptor.FixedInstanceKey is { } fixedKey
            && !(binding.Descriptor.GraphKeyComparer?.Equals(graphKey.UntypedValue, fixedKey.UntypedValue)
                ?? Equals(graphKey.UntypedValue, fixedKey.UntypedValue)))
        {
            throw Invalid("The supplied key does not identify this definition's fixed graph instance.");
        }

        var model = binding.Context.Model;
        var sql = binding.Context.GetService<ISqlGenerationHelper>();
        _header = Table(_tables.HeaderEntityName);
        _generations = Table(_tables.GenerationEntityName);
        _nodes = Table(_tables.NodeEntityName);
        _sources = new GraphSourceDescriptor[index.Sources.Count];

        // WHY: Source ordinals are persisted protocol values and must preserve declaration order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var ordinal = 0; ordinal < _sources.Length; ordinal++)
        {
            var path = index.Sources[ordinal].SourcePath;
            _sources[ordinal] = binding.Descriptor.Sources.Single(source => source.Path == path);
        }

        _graphValues = _sources[0].GraphKey is { } key
            ? graphKey.Split(key)
            : [];

        if (_graphValues.Length != _tables.GraphColumns.Count)
        {
            throw Invalid("Index storage does not match its complete graph address.");
        }

        GraphRelationalMutationTable Table(
            string name
        ) => new(model.FindEntityType(name) ?? throw Invalid("An index storage entity is missing."), sql);
    }

    /// <summary>Qualifies the complete private read population once for this borrowed session.</summary>
    private async Task PrepareReadAsync(
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);

        if (!_readQualified)
        {
            await _session
                .RequireReadViewAsync(
                    [_header.Metadata, _generations.Metadata, _nodes.Metadata],
                    cancellationToken)
                .ConfigureAwait(false);

            _readQualified = true;
        }

        Validate(cancellationToken);
    }

    /// <summary>Creates the owner row only under the caller's existing protected mutation boundary.</summary>
    internal async Task EnsureHeaderAsync(
        CancellationToken cancellationToken
    )
    {
        RequireWrite(cancellationToken);
        await PrepareReadAsync(cancellationToken)
            .ConfigureAwait(false);

        if (await Headers()
            .AnyAsync(cancellationToken)
            .ConfigureAwait(false))
        {
            return;
        }

        var values = Scope(_header);
        values.Add(Property(_header, "IndexSlot"), 0);
        values.Add(Property(_header, "ActiveGeneration"), null);
        await InsertAsync(_header, [values], cancellationToken)
            .ConfigureAwait(false);

        // WHY: A first-writer race is a broken/unheld caller protection contract, not permission for an implicit retry.
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Stages one complete generation without changing the active reader generation.</summary>
    internal async Task WriteGenerationAsync(
        Guid generation,
        long? root,
        long count,
        IAsyncEnumerable<GraphNodeIndexStoredNode<TNodeKey>> nodes,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentOutOfRangeException.ThrowIfNegative(count);

        if (count is 0 != root is null
            || root is < 0)
        {
            throw Invalid("An index generation requires a root exactly when it contains nodes.");
        }

        await EnsureHeaderAsync(cancellationToken)
            .ConfigureAwait(false);

        await InsertAsync(_generations, [GenerationValues(generation, root, count)], cancellationToken)
            .ConfigureAwait(false);

        var capacity = BatchCapacity();

        var batch = new List<Dictionary<IProperty, object?>>(capacity);
        long written = 0;
        long retained = 0;
        Exception? failure = null;

        try
        {
            await foreach (var node in nodes
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                Validate(cancellationToken);
                _session.Execution.AcquireTransition();
                _session.Execution.Retain(1, GraphRetainedRole.ProjectionRow);
                retained++;
                batch.Add(NodeValues(generation, node));
                written = checked(written + 1);

                if (written > count)
                {
                    throw Invalid("The staged index supplied more rows than its declared generation count.");
                }

                if (batch.Count == capacity)
                {
                    await InsertAsync(_nodes, batch, cancellationToken)
                        .ConfigureAwait(false);

                    batch.Clear();
                    _session.Execution.Release(retained, GraphRetainedRole.ProjectionRow);
                    retained = 0;
                }
            }

            if (written != count)
            {
                throw Invalid("The staged index supplied fewer rows than its declared generation count.");
            }

            if (batch.Count > 0)
            {
                await InsertAsync(_nodes, batch, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }
        finally
        {
            // WHY: Native batching bounds parameters and transient rows without retaining previous input pages.
            batch.Clear();
            failure = GraphReadCleanup.Release(_session.Execution, retained, failure, GraphRetainedRole.ProjectionRow);
            GraphReadCleanup.Throw(failure);
        }

        if (root is { } ordinal
            && !await QueryNodes(generation)
                .AnyAsync(
                    row => EF.Property<long>(row, "Ordinal") == ordinal,
                    cancellationToken)
                .ConfigureAwait(false))
        {
            throw Invalid("The staged index root does not identify a stored node.");
        }
    }

    // WHY: Generation values carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
    // object.
    private Dictionary<IProperty, object?> GenerationValues(
        Guid generation,
        long? root,
        long count
    )
    {
        var values = Scope(_generations);
        values.Add(Property(_generations, "Generation"), generation);
        values.Add(Property(_generations, "IndexSlot"), 0);
        values.Add(Property(_generations, "Root"), root);
        values.Add(Property(_generations, "Count"), count);

        return values;
    }

    /// <summary>Bounds one node batch by the native parameter budget and the remaining retained records.</summary>
    private int BatchCapacity()
    {
        var executor = _binding.Context.GetService<GraphQueryExecutor>();

        if (executor is not IGraphNodeIndexReadExecutor native)
        {
            throw Invalid("The selected graph executor has no qualified native parameter budget.");
        }

        var maximumParameters = native.NodeIndexPlatform.WorkspaceDialect.MaximumParameters(_session);
        var nativeCapacity = Math.Min(128, maximumParameters / _nodes.Properties.Count);

        if (nativeCapacity < 1)
        {
            throw Invalid("The native parameter budget cannot carry one complete index node.");
        }

        return (int)Math.Clamp(
            _session.Execution.RemainingRetainedRecords ?? nativeCapacity,
            1,
            nativeCapacity);
    }

    /// <summary>Atomically replaces the expected active generation without committing the Host transaction.</summary>
    internal async ValueTask<bool> TryPublishAsync(
        Guid? expectedActive,
        Guid generation,
        CancellationToken cancellationToken
    )
    {
        RequireWrite(cancellationToken);
        await PrepareReadAsync(cancellationToken)
            .ConfigureAwait(false);

        if (!await Generations(generation)
            .AnyAsync(cancellationToken)
            .ConfigureAwait(false))
        {
            throw Invalid("A published generation must already belong to this graph and named index.");
        }

        var command = Command();
        await using var commandDisposal = command.ConfigureAwait(false);
        var expected = Scope(_header);
        expected.Add(Property(_header, "IndexSlot"), 0);
        expected.Add(Property(_header, "ActiveGeneration"), expectedActive);
        var active = Property(_header, "ActiveGeneration");
        var replacement = _header.Bind(command, active, generation);
        var predicate = _header.Match(command, expected);
        command.CommandText = $$"""
            UPDATE {{_header.Address}} SET {{_header.Column(active)}} = {{replacement}} WHERE {{predicate}}
            """;

        var affected = await ExecuteAsync(command, cancellationToken)
            .ConfigureAwait(false);

        return affected switch
        {
            0 => false,
            1 => true,
            _ => throw Invalid("Generation publication affected more than its single owner row."),
        };
    }

    /// <summary>Retires an explicitly unreferenced nonactive generation; the caller owns reader retention.</summary>
    internal async Task RemoveGenerationAsync(
        Guid generation,
        CancellationToken cancellationToken
    )
    {
        RequireWrite(cancellationToken);
        var active = await ReadActiveAsync(cancellationToken)
            .ConfigureAwait(false);

        if (active?.Generation == generation)
        {
            throw Invalid("An active index generation cannot be retired.");
        }

        await DeleteAsync(_nodes, generation, cancellationToken)
            .ConfigureAwait(false);

        await DeleteAsync(_generations, generation, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Removes the owner and cascading private generations after the caller quiesces readers.</summary>
    internal async Task DropAsync(
        CancellationToken cancellationToken
    )
    {
        RequireWrite(cancellationToken);
        var command = Command();
        await using var commandDisposal = command.ConfigureAwait(false);
        var scope = Scope(_header);
        scope.Add(Property(_header, "IndexSlot"), 0);
        var predicate = _header.Match(command, scope);
        command.CommandText = $$"""DELETE FROM {{_header.Address}} WHERE {{predicate}}""";
        await ExecuteAsync(command, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Revalidates the borrowed session before returning a buffered row.</summary>
    internal void Validate(
        CancellationToken cancellationToken
    )
    {
        _binding.ValidateReferenceAddress();
        _session.Validate(_session.Execution, cancellationToken);
    }

    private void RequireWrite(
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);

        if (_session.MutationBoundary is null
            || _binding.Context.Database.CurrentTransaction is null)
        {
            throw Invalid("Index writes require the caller's protected Host mutation boundary and transaction.");
        }
    }

    private static IProperty Property(
        GraphRelationalMutationTable table,
        string name
    ) => table.Metadata.FindProperty(name) ?? throw Invalid("A mapped index storage coordinate is missing.");

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    private Dictionary<IProperty, object?> Scope(
        GraphRelationalMutationTable table
    )
    {
        var values = new Dictionary<IProperty, object?>(_graphValues.Length);

        // WHY: Graph coordinate order is the model-qualified canonical order, not dictionary enumeration order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _graphValues.Length; index++)
        {
            values.Add(Property(table, _tables.GraphColumns[index]), _graphValues[index]);
        }

        return values;
    }

    private static GraphQueryException Invalid(
        string message
    ) => new(GraphQueryFailureReason.InvalidRequest, message);
}
