namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphOrderedIndexSnapshot<TGraphKey, TNodeKey, TSortKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    private GraphKeyDescriptor ProcessNodeKey()
    {
        var path = _binding.Descriptor.Sources[0].SourcePath;

        return _binding.Execution.Descriptor.Sources.Single(source => source.Path == path)
                .Key
            ?? throw new GraphMappingException("The ordered index source has no complete node key.");
    }

    private GraphPage<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>> ProcessPage(
        Selection selection,
        GraphKeyDescriptor key,
        string binding,
        GraphPageRequest request,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        var process = _process
            ?? throw new ObjectDisposedException(
                GetType()
                    .Name);

        var backward = request is GraphPageRequest.Seek { Direction: SeekDirection.Backward };
        var reverse = selection.Reverse != backward;
        var skip = request is GraphPageRequest.Offset offset
            ? offset.Skip
            : 0;

        var filtered = selection.Lower is not null;
        long? total = null;

        if (request.IncludeCount)
        {
            // WHY: Only the whole tree has constant-time cardinality. A bounded view counts its range.
            total = filtered
                ? ReadSelection()
                    .LongCount()
                : process.Count;
        }

        using var buffer = new PageBuffer(execution);

        if (request.Take > 0
            && total is not 0)
        {
            var entries = request is GraphPageRequest.Seek { Position: { } position }
                ? SeekProcess(
                    process,
                    selection,
                    key,
                    position,
                    reverse,
                    execution,
                    cancellationToken)
                : ReadSelection();

            var remaining = request.Take;

            foreach (var entry in entries)
            {
                Validate();

                if (skip > 0)
                {
                    skip--;
                    continue;
                }

                buffer.Add(entry, ProcessPosition(binding, key, entry.Reference.Key));

                if (--remaining == 0)
                {
                    break;
                }
            }
        }

        Validate();
        execution.Checkpoint(cancellationToken);

        return buffer.Finish(total, backward);

        IEnumerable<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>> ReadSelection()
            => selection is { Lower: { } lower, Upper: { } upper }
                ? ProcessRange(
                    process,
                    lower,
                    selection.LowerInclusive,
                    upper,
                    selection.UpperInclusive,
                    reverse,
                    execution,
                    cancellationToken)
                : process.Enumerate(reverse, execution, cancellationToken);
    }

    /// <summary>Continues a page after an imported position, kept inside a filtered selection.</summary>
    private IEnumerable<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>> SeekProcess(
        GraphOrderedIndex<TGraphKey, TNodeKey, TSortKey> process,
        Selection selection,
        GraphKeyDescriptor key,
        GraphPagePosition position,
        bool reverse,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        var reference = ProcessReference(key, position);

        if (!process.TryGet(reference, out var anchor, cancellationToken))
        {
            throw new GraphQueryException(GraphQueryFailureReason.InvalidPosition, "Unknown index identity.");
        }

        var entries = process.Seek(anchor, reverse, execution, cancellationToken);

        if (selection.Lower is not { } lower
            || selection.Upper is not { } upper)
        {
            return entries;
        }

        var first = Compose(lower);
        var last = Compose(upper);

        // WHY: An imported position must never widen a filtered selection, even if its identity was forged.
        if (!Inside(anchor.SortKey))
        {
            throw new GraphQueryException(GraphQueryFailureReason.InvalidPosition, "Anchor outside index range.");
        }

        return entries.TakeWhile(entry => Inside(entry.SortKey));

        bool Inside(
            TSortKey sort
        )
        {
            var low = process.CompareKeys(sort, first, execution, cancellationToken);
            var high = process.CompareKeys(sort, last, execution, cancellationToken);

            return (low > 0 || (low == 0 && selection.LowerInclusive))
                && (high < 0 || (high == 0 && selection.UpperInclusive));
        }
    }

    private NodeReference<TGraphKey, TNodeKey> ProcessReference(
        GraphKeyDescriptor key,
        GraphPagePosition position
    )
    {
        if (position.Values[^1] is not true)
        {
            throw new GraphQueryException(GraphQueryFailureReason.InvalidPosition, "Invalid process index marker.");
        }

        var values = new object?[key.Components.Count];

        // WHY: Component order belongs to the mapped node identity, independent of sort direction.
        for (var index = 0; index < values.Length; index++)
        {
            var value = GraphScalarValueCodec.Clone(position.Values[index]);
            values[index] = value is not null && key.Components[index].Converter is { } converter
                ? converter.ConvertFromProvider(value)
                : value;
        }

        return new NodeReference<TGraphKey, TNodeKey>(
            _binding.Graph,
            GraphRelationalProjection.Compose<TNodeKey>(key, values));
    }

    private static GraphPagePosition ProcessPosition(
        string binding,
        GraphKeyDescriptor key,
        TNodeKey node
    )
    {
        var components = GraphRelationalProjection.Split(key, node);
        var values = new object?[components.Length + 1];

        // WHY: Use mapped scalars for export even when node identities are custom value types.
        for (var index = 0; index < components.Length; index++)
        {
            var value = components[index];
            values[index] = value is not null && key.Components[index].Converter is { } converter
                ? converter.ConvertToProvider(value)
                : value;
        }

        values[^1] = true;

        return new GraphPagePosition(binding, values);
    }
}
