namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphOrderedIndexSnapshot<TGraphKey, TNodeKey, TSortKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    private GraphNodeIndexWindow<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>>? Window(
        Selection selection,
        string binding
    )
    {
        var processKey = _process is null
            ? null
            : ProcessNodeKey();

        var components = processKey?.Components ?? SortKey.Components;

        if (components.Count >= GraphPagePosition.MaximumComponents)
        {
            return null;
        }

        var types = new Type[components.Count + 1];

        // WHY: Keep converter-backed wire values independent of user-defined sort classes.
        for (var index = 0; index < types.Length - 1; index++)
        {
            var component = components[index];
            var type = component.Converter?.ProviderClrType ?? component.ClrType;

            try
            {
                _ = GraphScalarValueCodec.TypeTag(type);
            }
            catch (FormatException)
            {
                // WHY: An unencodable sort key still supports sequential ordinal paging.
                return null;
            }

            types[index] = component.Property?.IsNullable is true
                && type.IsValueType
                && Nullable.GetUnderlyingType(type) is null
                    ? typeof(Nullable<>).MakeGenericType(type)
                    : type;
        }

        if (processKey is not null)
        {
            // WHY: The immutable process generation already has a complete identity-to-position lookup.
            // A marker keeps even scalar node keys distinct from legacy ordinal-only positions.
            types[^1] = typeof(bool);

            return new GraphNodeIndexWindow<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>>(
                types,
                (request, execution, cancellationToken) => Task.FromResult(
                    ProcessPage(selection, processKey, binding, request, execution, cancellationToken)));
        }

        types[^1] = typeof(long);

        return new GraphNodeIndexWindow<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>>(
            types,
            (request, execution, cancellationToken) => GraphNodeIndexReadOperation.RunAsync(
                _binding.Host,
                _binding.Platform,
                execution,
                (session, operationCancellationToken) => PageInSessionAsync(
                    selection,
                    binding,
                    request,
                    session,
                    execution,
                    operationCancellationToken),
                cancellationToken));
    }

    private async ValueTask<GraphPage<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>>> PageInSessionAsync(
        Selection selection,
        string binding,
        GraphPageRequest request,
        GraphRelationalReadSession session,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        var store = Store(session);
        await store
            .RequireGenerationAsync(Generation, cancellationToken)
            .ConfigureAwait(false);

        var backward = request is GraphPageRequest.Seek { Direction: SeekDirection.Backward };
        var query = Select(store, selection, backward);
        long? total = null;

        if (request.IncludeCount)
        {
            // WHY: Count before applying the page fence, under the same retained native read view.
            total = await query
                .LongCountAsync(cancellationToken)
                .ConfigureAwait(false);

            session.Validate(execution, cancellationToken);
            Validate();
        }

        if (request.Take == 0
            || total is 0)
        {
            return new GraphPage<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>>([], total, []);
        }

        if (request is GraphPageRequest.Seek { Position: { } position })
        {
            var row = Expression.Parameter(typeof(Dictionary<string, object>), "indexSeek");
            var values = ReadSortValues(position);
            var ordinal = (long)position.Values[^1]!;
            var predicate = Boundary(row, values, selection.Reverse == backward, false, ordinal);
            query = query.Where(Expression.Lambda<Func<Dictionary<string, object>, bool>>(predicate, row));
        }
        else if (request is GraphPageRequest.Offset { Skip: > 0 } offset)
        {
            query = query.Skip(checked((int)offset.Skip));
        }

        using var buffer = new PageBuffer(execution);
        var reader = GraphNodeIndexReadOperation.ReadInSessionAsync(
            session,
            execution,
            _ => query
                .Take(request.Take)
                .AsAsyncEnumerable(),
            row =>
            {
                Validate();
                execution.AcquireTransition();
                var node = store.CaptureNode(row);

                return (Entry: Entry(node), Position: Position(binding, node));
            },
            cancellationToken);

        // WHY: The native reader and the consumer use the same operation token throughout the page.
        // ReSharper disable once RedundantWithCancellation
        await foreach (var item in reader
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            buffer.Add(item.Entry, item.Position);
        }

        Validate();
        session.Validate(execution, cancellationToken);

        return buffer.Finish(total, backward);
    }

    private GraphPagePosition Position(
        string binding,
        GraphNodeIndexStoredNode<TNodeKey> node
    )
    {
        var values = new object?[SortKey.Components.Count + 1];

        // WHY: Ordinal breaks duplicate-key ties and is stable for the entire captured generation.
        for (var index = 0; index < values.Length - 1; index++)
        {
            var value = node.SortComponents[index];
            values[index] = value is not null && SortKey.Components[index].Converter is { } converter
                ? converter.ConvertToProvider(value)
                : value;
        }

        values[^1] = node.Ordinal;

        return new GraphPagePosition(binding, values);
    }

    // WHY: Native coordinates can mix mapped scalar types in a single composite sort key.
    private object?[] ReadSortValues(
        GraphPagePosition position
    )
    {
        if (position.Values[^1] is not long ordinal
            || ordinal < 0)
        {
            throw new GraphQueryException(GraphQueryFailureReason.InvalidPosition, "Invalid stored index ordinal.");
        }

        var values = new object?[SortKey.Components.Count];

        // WHY: Decode into fresh storage because callers may reuse the same exported position.
        for (var index = 0; index < values.Length; index++)
        {
            var value = GraphScalarValueCodec.Clone(position.Values[index]);
            values[index] = value is not null && SortKey.Components[index].Converter is { } converter
                ? converter.ConvertFromProvider(value)
                : value;
        }

        return values;
    }

    private sealed class PageBuffer : IDisposable
    {
        private readonly List<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>> _entries = [];
        private readonly GraphExecutionScope _execution;
        private readonly List<GraphPagePosition> _positions = [];
        private int _rows;
        private int _summaries;

        internal PageBuffer(
            GraphExecutionScope execution
        )
        {
            _execution = execution;
        }

        public void Dispose()
        {
            _execution.Release(_summaries, GraphRetainedRole.BoundarySummary);
            _execution.Release(_rows, GraphRetainedRole.ProjectionRow);
        }

        internal void Add(
            GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey> entry,
            GraphPagePosition position
        )
        {
            _execution.Retain(1, GraphRetainedRole.ProjectionRow);
            _rows++;
            _execution.Retain(1, GraphRetainedRole.BoundarySummary);
            _summaries++;
            _entries.Add(entry);
            _positions.Add(position);
        }

        internal GraphPage<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>> Finish(
            long? total,
            bool backward
        )
        {
            if (backward)
            {
                _entries.Reverse();
                _positions.Reverse();
            }

            return new GraphPage<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>>(
                _entries.ToArray(),
                total,
                _positions.ToArray());
        }
    }
}
