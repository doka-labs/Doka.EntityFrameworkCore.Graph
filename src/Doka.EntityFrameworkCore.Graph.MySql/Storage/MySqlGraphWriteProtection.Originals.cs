namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Resolves and retains logical original addresses through their actual protected endpoint families.</summary>
internal sealed partial class MySqlGraphWriteProtection
{
    private async ValueTask ResolveOriginalsAsync<TNodeKey, TEdgeKey>(
        TEdgeKey key,
        EdgeKind? requestedKind,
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
            _addressFrom = await RequireNodeAsync(GraphSourceKey.Of(simple.First), cancellationToken)
                .ConfigureAwait(false);

            _addressTo = await RequireNodeAsync(GraphSourceKey.Of(simple.Second), cancellationToken)
                .ConfigureAwait(false);
        }

        if (kind is { } actualKind)
        {
            var from = _addressFrom ?? From!;
            var to = _addressTo ?? To!;
            var self = await SameNodeAsync(from, to, cancellationToken)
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

                // WHY: A physical source can represent only one orientation of a cross-family
                // undirected edge. Check both complete families before reading either mapped tuple.
                address = forward
                    ? EdgeAddress(source, _addressFrom!, _addressTo!, kind!.Value)
                    : EdgeAddress(source, _addressTo!, _addressFrom!, kind!.Value);

                if (forward && backward)
                {
                    reverse = EdgeAddress(source, _addressTo!, _addressFrom!, kind.Value);
                }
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

            if (_originalAddresses is not null)
            {
                _originalAddresses.Add(
                    source,
                    new OriginalAddress(
                        table
                        ?? throw Invariant("A derived original lost its actual guarded native table."),
                        address,
                        reverse,
                        nativeAddress));
            }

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

    /// <summary>Binds creation to the actual held addition key and its qualified endpoint family.</summary>
    internal async ValueTask<CreationAddress?> BindOriginalCreationValuesAsync(
        GraphSourceDescriptor source,
        EdgeKind kind,
        CancellationToken cancellationToken
    )
    {
        Validate();

        if (_additionKey is null
            || From is not { } from
            || To is not { } to
            || source.Kind is not GraphSourceKind.Edge
            || Descriptor.Sources.All(candidate => !ReferenceEquals(candidate, source)))
        {
            throw new InvalidOperationException("Original creation requires this actual protected addition.");
        }

        await RequireClaimedStructureAsync(null, kind, cancellationToken)
            .ConfigureAwait(false);

        var forward = await CanAddressEndpointAsync(source.SourceKey!, from, cancellationToken)
                .ConfigureAwait(false)
            && await CanAddressEndpointAsync(source.TargetKey!, to, cancellationToken)
                .ConfigureAwait(false);

        var backward = kind is EdgeKind.Undirected
            && await CanAddressEndpointAsync(source.SourceKey!, to, cancellationToken)
                .ConfigureAwait(false)
            && await CanAddressEndpointAsync(source.TargetKey!, from, cancellationToken)
                .ConfigureAwait(false);

        if ((!forward && !backward)
            || (Descriptor.IsMultigraph
                && !await AcceptLiteralsAsync(source.Key!, _additionKey, cancellationToken)
                    .ConfigureAwait(false)))
        {
            return null;
        }

        var reversed = !forward;
        var values = EdgeAddress(
            source,
            reversed
                ? to
                : from,
            reversed
                ? from
                : to,
            kind);

        Dictionary<IProperty, object?> held;

        if (Descriptor.IsMultigraph)
        {
            held = KeyValues(source, source.Key!, _additionKey);

            foreach (var pair in held)
            {
                values[pair.Key] = pair.Value;
            }
        }
        else
        {
            held = new Dictionary<IProperty, object?>(values);
        }

        if (source.Metadata.FindDiscriminatorProperty() is { } discriminator)
        {
            var value = source.Metadata.GetDiscriminatorValue()
                ?? throw Unsupported("The selected TPH source has no retained actual discriminator value.");

            if (!await MatchCreationDiscriminatorAsync(source, values, discriminator, value, cancellationToken)
                .ConfigureAwait(false))
            {
                return null;
            }

            // WHY: The selected EF leaf owns this structural constant; Host initialization is not invoked.
            values[discriminator] = value;
        }

        var address = RetainCreationAddress(
            source,
            held,
            from,
            to,
            kind,
            forward,
            backward,
            reversed);

        return new CreationAddress(this, source, address, values, kind);
    }

    /// <summary>Forwards mapped discriminator equality without an additional asynchronous state machine.</summary>
    private ValueTask<bool> MatchCreationDiscriminatorAsync(
        GraphSourceDescriptor source,
        Dictionary<IProperty, object?> values,
        IProperty discriminator,
        object value,
        CancellationToken cancellationToken
    )
    {
        if (!values.TryGetValue(discriminator, out var supplied))
        {
            return ValueTask.FromResult(true);
        }

        var creation = source.CreationProperties.SingleOrDefault(item =>
            ReferenceEquals(item.Property.Metadata, discriminator));

        if (creation?.Property.NativeFacts is not { Count: 1 } facts)
        {
            throw Unsupported("The selected discriminator has no qualified native creation-column facts.");
        }

        return MySqlGraphNativeLiteralEquality.MatchMappedAsync(
            Frame,
            discriminator.GetRelationalTypeMapping(),
            facts[0].Collation,
            supplied,
            value,
            cancellationToken);
    }

    /// <summary>Retains the complete creation address under this operation's existing native barrier.</summary>
    private OriginalAddress RetainCreationAddress(
        GraphSourceDescriptor source,
        Dictionary<IProperty, object?> held,
        ProtectedRow from,
        ProtectedRow to,
        EdgeKind kind,
        bool forward,
        bool backward,
        bool reversed
    )
    {
        _originalAddresses ??= [];

        if (!_originalAddresses.TryGetValue(source, out var address))
        {
            // WHY: The no-adjacency route already holds its complete unfiltered physical
            // scope. Retain its exact logical address only when an actual creation consumes it.
            if (TryRequireSourceScope(source) is null)
            {
                throw Invariant("The addition source has no actual held physical or logical barrier.");
            }

            var table = SourceWitnesses.ModelTable(source.Metadata);

            var reverse = !Descriptor.IsMultigraph && forward && backward
                ? EdgeAddress(
                    source,
                    reversed
                        ? from
                        : to,
                    reversed
                        ? to
                        : from,
                    kind)
                : null;

            address = new OriginalAddress(table, held, reverse, null);
            _originalAddresses.Add(source, address);
        }

        return address;
    }

    /// <summary>
    /// Reads the inserted row through its same held address and verifies actual structure and participation.
    /// </summary>
    internal async ValueTask<ProtectedRow> ReadInsertedOriginalAsync(
        GraphSourceDescriptor source,
        CreationAddress creation,
        CancellationToken cancellationToken
    )
    {
        Validate();
        creation.Require(this, source);
        var row = await CaptureReadbackAsync(
                source,
                creation.Address.Forward,
                cancellationToken,
                creation.Address.Native?.Primary(Frame, creation.Address.Table))
            .ConfigureAwait(false);

        if (row is null
            && creation.Address.Reverse is { } reverse)
        {
            row = await CaptureReadbackAsync(
                    source,
                    reverse,
                    cancellationToken,
                    creation.Address.Native?.Alternative(Frame, creation.Address.Table))
                .ConfigureAwait(false);
        }

        if (row is null)
        {
            throw Invariant("The inserted original does not participate at its exact held native address.");
        }

        await RequireOriginalAddressAsync(source, row.Root, row.Values, cancellationToken)
            .ConfigureAwait(false);

        await RequireClaimedStructureAsync(row, creation.Kind, cancellationToken)
            .ConfigureAwait(false);

        return row;
    }

    /// <summary>
    /// Checks a creation or existing original claim through the same qualified native node authority.
    /// </summary>
    internal async ValueTask RequireClaimedStructureAsync(
        ProtectedRow? existing,
        EdgeKind kind,
        CancellationToken cancellationToken
    )
    {
        Validate();
        var from = From ?? throw Invariant("The addition has no protected claimed source.");
        var to = To ?? throw Invariant("The addition has no protected claimed target.");
        _ = GraphArcSet.Create(
            Descriptor.Rules,
            kind,
            await SameNodeAsync(from, to, cancellationToken)
                .ConfigureAwait(false));

        if (existing is null)
        {
            if (!Descriptor.IsMultigraph
                && (_addressKind != kind
                    || AddressFrom is not { } addressFrom
                    || AddressTo is not { } addressTo
                    || !await SameStructureAsync(from, to, addressFrom, addressTo, kind, cancellationToken)
                        .ConfigureAwait(false)))
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.IdentityConflict,
                    "The claimed structure differs from the complete addressed simple-edge identity.");
            }

            return;
        }

        if (!_rows.Contains(existing))
        {
            throw new InvalidOperationException("The claimed original is not this protection's actual captured row.");
        }

        var endpoints = await ReadOriginalEndpointsAsync(
                existing.Source,
                existing.Root,
                existing.Values,
                cancellationToken)
            .ConfigureAwait(false);

        Exception? failure = null;

        try
        {
            if (endpoints.Kind != kind
                || !await SameStructureAsync(from, to, endpoints.From, endpoints.To, kind, cancellationToken)
                    .ConfigureAwait(false))
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.IdentityConflict,
                    "The existing original differs from the explicitly claimed structure.");
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = endpoints.Release(failure);
        GraphReadCleanup.Throw(failure);
    }

    private async ValueTask<bool> SameStructureAsync(
        ProtectedRow from,
        ProtectedRow to,
        ProtectedRow actualFrom,
        ProtectedRow actualTo,
        EdgeKind kind,
        CancellationToken cancellationToken
    )
    {
        if (await SameNodeAsync(from, actualFrom, cancellationToken)
                .ConfigureAwait(false)
            && await SameNodeAsync(to, actualTo, cancellationToken)
                .ConfigureAwait(false))
        {
            return true;
        }

        return kind is EdgeKind.Undirected
            && await SameNodeAsync(from, actualTo, cancellationToken)
                .ConfigureAwait(false)
            && await SameNodeAsync(to, actualFrom, cancellationToken)
                .ConfigureAwait(false);
    }

    /// <summary>
    /// Checks actual post-DML physical readback against this operation's complete held logical address.
    /// </summary>
    internal async ValueTask RequireOriginalAddressAsync(
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        CancellationToken cancellationToken
    )
    {
        Validate();
        root.ValidateOwner(Frame, source, GraphKey, this);

        var address = _hostOriginalAddresses?.GetValueOrDefault(row)
            ?? _originalAddresses?.GetValueOrDefault(source);

        if (address is null)
        {
            throw Invariant("The actual original source has no logical address held by this operation.");
        }

        List<MySqlGraphParameter> parameters = [];
        var held = address.Table.Match(address.Forward, parameters);

        if (address.Reverse is not null)
        {
            held = $$"""({{held}}) OR ({{address.Table.Match(address.Reverse, parameters)}})""";
        }

        var locator = source.Metadata.FindPrimaryKey()
                ?.Properties
            ?? throw Invariant("Original correlation requires its actual complete physical primary key.");

        var actual = new Dictionary<IProperty, object?>(locator.Count);

        // WHY: RequireOriginalAddressAsync appends locator entries directly in their existing traversal order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < locator.Count; index++)
        {
            actual.Add(locator[index], root.Value(row, locator[index]));
        }

        var sql = $$"""
            SELECT 1 FROM {{address.Table.Address}} WHERE ({{held}}) AND
             ({{address.Table.Match(actual, parameters)}}) LOCK IN SHARE MODE
            """;

        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            reader = await MySqlGraphCommand
                .ReadAsync(
                    Frame.Lease,
                    Frame.Execution,
                    sql,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            if (!await reader
                .DbDataReader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invariant("The actual post-DML original does not match this operation's held native identity.");
            }

            Frame.Execution.AcquireTransition();
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(Frame.Boundary, reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        Validate();
    }

    private async ValueTask RetainOriginalAsync(
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?> address,
        CancellationToken cancellationToken,
        MySqlGraphNativeProtectionRead.Prefix? nativeAddress = null
    )
    {
        var row = await CaptureAsync(source, address, cancellationToken, nativeAddress)
            .ConfigureAwait(false);

        if (row is null)
        {
            return;
        }

        // WHY: RetainOriginalAsync walks _originals in stored order, completing each native operation before
        // advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _originals.Count; index++)
        {
            if (await SamePhysicalAsync(_originals[index], row, cancellationToken)
                .ConfigureAwait(false))
            {
                return;
            }
        }

        _originals.Add(row);
    }

    private Dictionary<IProperty, object?> EdgeAddress(
        GraphSourceDescriptor source,
        ProtectedRow from,
        ProtectedRow to,
        EdgeKind kind
    )
    {
        var values = ScopeValues(source);
        AddEndpointValues(values, source.SourceKey!, from);
        AddEndpointValues(values, source.TargetKey!, to);

        if (source.EdgeKind is { } discriminator)
        {
            var mapped = MySqlGraphOriginalIdentity.KindConstant(source, kind);

            values[discriminator.Metadata] = mapped.Value;
        }

        return values;
    }

    private static void AddEndpointValues(
        Dictionary<IProperty, object?> values,
        GraphKeyDescriptor endpoint,
        ProtectedRow principal
    )
    {
        if (endpoint.BindingKind is GraphEndpointBindingKind.PrincipalJoin)
        {
            for (var index = 0; index < endpoint.DependentForeignKey.Count; index++)
            {
                values[endpoint.DependentForeignKey[index].Metadata] =
                    principal.Value(endpoint.PrincipalKey[index].Metadata);
            }
        }
        else
        {
            var parts = principal.Root.Components(principal.Source.Key!, principal.Values);

            for (var index = 0; index < endpoint.Components.Count; index++)
            {
                if (endpoint.Components[index].Property is { } property)
                {
                    values[property.Metadata] = parts[index];
                }
            }
        }
    }

    private async ValueTask LockLogicalAsync<TEdgeKey>(
        TEdgeKey key,
        CancellationToken cancellationToken
    )
        where TEdgeKey : notnull
    {
        if (Descriptor.Adjacency is not { } adjacency)
        {
            return;
        }

        var table = _tables[Descriptor.IsMultigraph
            ? GraphAdjacencyTableRole.MultiOwner
            : GraphAdjacencyTableRole.SimpleArc];

        // WHY: LockLogicalAsync walks GenerationState.Generations in stored order, completing each native operation
        // before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < GenerationState.Generations.Count; index++)
        {
            var generation = GenerationState.Generations[index];

            if (GenerationState.IsPartialOnlineGeneration(generation))
            {
                // WHY: The complete active guard protects the logical address. A partial target
                // may not yet contain either compact endpoint and cannot supply a before proof.
                continue;
            }

            var values = ScopeValues(table);
            values.Add(table.Property("Generation"), generation);
            Dictionary<IProperty, object?>? reverse = null;

            if (Descriptor.IsMultigraph)
            {
                var identity = Descriptor.Sources.First(source => source.Kind is GraphSourceKind.Edge)
                    .Key!;

                var parts = MySqlGraphProjection.Split(identity, key);

                for (var component = 0; component < parts.Length; component++)
                {
                    values.Add(
                        table.Property("L" + component.ToString(CultureInfo.InvariantCulture)),
                        parts[component]);
                }
            }
            else
            {
                values.Add(table.Property("Kind"), (byte)_addressKind!.Value);
                var from = _addressFrom!;
                var to = _addressTo!;

                if (adjacency.Tables.Any(role => role.Role is GraphAdjacencyTableRole.CompactNode))
                {
                    values.Add(
                        table.Property("FromNode"),
                        await FindCompactNodeAsync(
                                from,
                                generation,
                                cancellationToken)
                            .ConfigureAwait(false));

                    values.Add(
                        table.Property("ToNode"),
                        await FindCompactNodeAsync(
                                to,
                                generation,
                                cancellationToken)
                            .ConfigureAwait(false));

                    if (_arcs.Count == 2)
                    {
                        reverse = new Dictionary<IProperty, object?>(values)
                        {
                            [table.Property("FromNode")] = values[table.Property("ToNode")],
                            [table.Property("ToNode")] = values[table.Property("FromNode")],
                        };
                    }
                }
                else
                {
                    if (_arcs.Count == 2)
                    {
                        reverse = new Dictionary<IProperty, object?>(values);
                    }

                    // WHY: A reused narrow Host anchor can have a different CLR type from the
                    // canonical node key. Logical locking and actual insertion share one native
                    // endpoint decoder, including its independent canonical equality coordinates.
                    MySqlGraphAdjacencyStore.AddEndpointValues(values, this, from, GraphAdjacencyEndpointSide.From);
                    MySqlGraphAdjacencyStore.AddEndpointValues(values, this, to, GraphAdjacencyEndpointSide.To);

                    if (reverse is not null)
                    {
                        MySqlGraphAdjacencyStore.AddEndpointValues(reverse, this, to, GraphAdjacencyEndpointSide.From);
                        MySqlGraphAdjacencyStore.AddEndpointValues(reverse, this, from, GraphAdjacencyEndpointSide.To);
                    }
                }
            }

            var guardIndex = await MySqlGraphNativeIndexQualification
                .QualifyIndexAsync(
                    Frame,
                    table,
                    values.Keys.ToArray(),
                    cancellationToken)
                .ConfigureAwait(false);

            // WHY: Both undirected addresses enter one native primary-index range query. No CLR
            // string/Guid ordering, componentwise Min/Max or ORDER BY-only locking claim is used.
            await DrainAsync(table, values, reverse, guardIndex, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private ValueTask<ulong> FindCompactNodeAsync(
        ProtectedRow node,
        ulong generation,
        CancellationToken cancellationToken
    ) => MySqlGraphCompactReferences.GetNodeAsync(
        this,
        generation,
        node.Source,
        node.Root,
        node.Values,
        cancellationToken);

    private async ValueTask<NativeRow?> ReadSingleAsync(
        MySqlGraphMutationTable table,
        IReadOnlyDictionary<IProperty, object?> values,
        bool update,
        CancellationToken cancellationToken
    )
    {
        Frame.Execution.Retain(1);
        MySqlGraphNativeProtectionRead? protectionRead = null;
        NativeRow? result = null;
        Exception? failure = null;

        try
        {
            protectionRead = await MySqlGraphNativeProtectionRead
                .OpenAsync(
                    Frame,
                    table,
                    table.Properties,
                    values,
                    null,
                    update
                        ? MySqlGraphWriterLock.Update
                        : MySqlGraphWriterLock.Share,
                    cancellationToken)
                .ConfigureAwait(false);

            var reader = protectionRead.Reader;

            if (await reader
                .DbDataReader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                Frame.Execution.AcquireTransition();
                var row = new object?[table.Properties.Length];

                for (var index = 0; index < row.Length; index++)
                {
                    row[index] = MySqlGraphValueReader.ReadValue(
                        reader.DbDataReader,
                        index,
                        table
                            .Properties[index]
                            .GetRelationalTypeMapping());
                }

                if (await reader
                    .DbDataReader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    throw Invariant("A complete native principal address returned multiple physical rows.");
                }

                result = new NativeRow(table, row, Frame.Execution);
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(Frame.Boundary, protectionRead, failure)
            .ConfigureAwait(false);

        if (failure is null)
        {
            try
            {
                await (protectionRead ?? throw Invariant("The native header protection reader is absent."))
                    .CompleteAsync(cancellationToken)
                    .ConfigureAwait(false);

                Frame.Validate(cancellationToken);
            }
            catch (Exception validation)
            {
                failure = validation;
            }
        }

        if (failure is not null
            || result is null)
        {
            if (result is not null)
            {
                var cleanup = GraphReadCleanup.Capture(result, null);

                if (cleanup is not null)
                {
                    failure = MySqlGraphMutationCleanup.Append(Frame.Boundary, failure, cleanup);
                }
            }
            else
            {
                failure = MySqlGraphMutationCleanup.Release(Frame.Boundary, Frame.Execution, 1, failure);
            }

            GraphReadCleanup.Throw(failure);

            return null;
        }

        return result;
    }

    private ValueTask<int> InsertAsync(
        MySqlGraphMutationTable table,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken
    ) => table.InsertAsync(this, values, cancellationToken);
}
