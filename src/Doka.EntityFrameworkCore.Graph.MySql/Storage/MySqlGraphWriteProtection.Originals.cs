namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Resolves and retains logical original addresses through their actual protected endpoint families.</summary>
internal sealed partial class MySqlGraphWriteProtection
{
    // WHY: Custom equality or mutable operands cannot establish identical database inputs.
    private bool CanReuseEndpoints<TNodeKey>() => IsJournalChild
        && (typeof(TNodeKey) == typeof(int) || typeof(TNodeKey) == typeof(long) || typeof(TNodeKey) == typeof(string));

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    private async Task ResolveOriginalsAsync<TNodeKey, TEdgeKey>(
        TEdgeKey key,
        EdgeKind? requestedKind,
        bool sameOperands,
        CancellationToken cancellationToken
    )
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var kind = requestedKind;

        if (!Descriptor.IsMultigraph)
        {
            if (key is not SimpleEdgeKey<TNodeKey> simple)
            {
                throw Invariant("A simple graph requires its complete structural edge identity.");
            }

            simple.EnsureValid();
            kind = simple.Kind;

            // WHY: The same local acquisition just locked these exact scalar operands. No callback
            // or write intervenes. Different spellings still require independent native resolution.
            if (sameOperands)
            {
                _addressFrom = From;
                _addressTo = To;
            }
            else
            {
                _addressFrom = await RequireNodeAsync(GraphSourceKey.Of(simple.First), cancellationToken)
                    .ConfigureAwait(false);

                _addressTo = await RequireNodeAsync(GraphSourceKey.Of(simple.Second), cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        if (kind is { } actualKind)
        {
            var from = _addressFrom ?? From!;
            var to = _addressTo ?? To!;

            // WHY: A directed edge has one orientation even when both native operands are aliases
            // of the same principal. If self-loops are allowed, equality cannot affect admission
            // or orientation. Keep both native row lookups and never infer identity from CLR keys.
            var needsEquality = !sameOperands
                || actualKind is not EdgeKind.Directed
                || !Descriptor.Rules.AllowSelfLoops;

            var self = needsEquality
                && await SameNodeAsync(from, to, cancellationToken)
                    .ConfigureAwait(false);

            _arcs = GraphArcSet.Create(Descriptor.Rules, actualKind, self);
            _addressKind = actualKind;
        }

        var edgeKey = GraphSourceKey.Of(key);

        // WHY: ResolveOriginalsAsync walks Descriptor.Sources in stored order, completing each native operation
        // before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < Descriptor.Sources.Count; index++)
        {
            var source = Descriptor.Sources[index];

            if (source.Kind is not GraphSourceKind.Edge)
            {
                continue;
            }

            Dictionary<IProperty, object?> address;
            Dictionary<IProperty, object?>? reverse = null;

            if (Descriptor.IsMultigraph)
            {
                if (source.Key is not { } identity
                    || !await AcceptLiteralsAsync(identity, edgeKey, cancellationToken)
                        .ConfigureAwait(false))
                {
                    continue;
                }

                address = KeyValues(source, identity, edgeKey);
            }
            else
            {
                var forward = await CanAddressEndpointAsync(source.SourceKey!, _addressFrom!, cancellationToken)
                        .ConfigureAwait(false)
                    && await CanAddressEndpointAsync(source.TargetKey!, _addressTo!, cancellationToken)
                        .ConfigureAwait(false);

                var backward = _arcs.Count == 2
                    && await CanAddressEndpointAsync(source.SourceKey!, _addressTo!, cancellationToken)
                        .ConfigureAwait(false)
                    && await CanAddressEndpointAsync(source.TargetKey!, _addressFrom!, cancellationToken)
                        .ConfigureAwait(false);

                if (!forward
                    && !backward)
                {
                    continue;
                }

                address = OrientedAddress(source, forward, backward, kind!.Value, out reverse);
            }

            MySqlGraphMutationTable? table = null;
            MySqlGraphNativeProtectionRead.Prefix? nativeAddress = null;

            if (TryRequireSourceScope(source) is null)
            {
                table = SourceWitnesses.ModelTable(source.Metadata);
                var guardIndex = await MySqlGraphNativeIndexQualification
                    .QualifyIndexAsync(
                        Frame,
                        table,
                        address.Keys.ToArray(),
                        cancellationToken)
                    .ConfigureAwait(false);

                var completed = await DrainAsync(table, address, reverse, guardIndex, cancellationToken)
                    .ConfigureAwait(false);

                nativeAddress = completed.RequireNativePrefix(Frame, table);
            }

            RecordOriginalAddress(source, table, address, reverse, nativeAddress);

            await RetainOriginalAsync(
                    source,
                    address,
                    cancellationToken,
                    nativeAddress?.Primary(
                        Frame,
                        table
                        ?? throw Invariant("The captured original address has no actual native table.")))
                .ConfigureAwait(false);

            if (reverse is not null)
            {
                await RetainOriginalAsync(
                        source,
                        reverse,
                        cancellationToken,
                        nativeAddress?.Alternative(
                            Frame,
                            table
                            ?? throw Invariant("The captured reverse address has no actual native table.")))
                    .ConfigureAwait(false);
            }
        }

        if (_originals.Count > 1)
        {
            throw Invariant("Different physical sources claim the same complete logical edge identity.");
        }
    }

    private Dictionary<IProperty, object?> OrientedAddress(
        GraphSourceDescriptor source,
        bool forward,
        bool backward,
        EdgeKind kind,
        out Dictionary<IProperty, object?>? reverse
    )
    {
        // WHY: A physical source can represent only one orientation of a cross-family
        // undirected edge. Check both complete families before reading either mapped tuple.
        var address = forward
            ? EdgeAddress(source, _addressFrom!, _addressTo!, kind)
            : EdgeAddress(source, _addressTo!, _addressFrom!, kind);

        reverse = forward && backward
            ? EdgeAddress(source, _addressTo!, _addressFrom!, kind)
            : null;

        return address;
    }

    private void RecordOriginalAddress(
        GraphSourceDescriptor source,
        MySqlGraphMutationTable? table,
        Dictionary<IProperty, object?> address,
        Dictionary<IProperty, object?>? reverse,
        MySqlGraphNativeProtectionRead.Prefix? nativeAddress
    ) => _originalAddresses?.Add(
        source,
        new OriginalAddress(
            table
            ?? throw Invariant("A derived original lost its actual guarded native table."),
            address,
            reverse,
            nativeAddress));
}
