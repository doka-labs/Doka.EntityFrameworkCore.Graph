namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Captures current scalar witnesses and canonical equality under the existing source authority.</summary>
internal sealed partial class MySqlGraphWriteProtection
{
    private async ValueTask<MySqlGraphNativeProtectionRead> DrainAsync(
        MySqlGraphMutationTable table,
        IReadOnlyDictionary<IProperty, object?> values,
        IReadOnlyDictionary<IProperty, object?>? alternative,
        string index,
        CancellationToken cancellationToken,
        MySqlGraphWriterLock locking = MySqlGraphWriterLock.Update
    )
    {
        // WHY: The sole native range producer captures the prefix once and chooses wide S
        // versus constant X projection. This caller never rebuilds that native statement.
        MySqlGraphNativeProtectionRead? protectionRead = null;
        Exception? failure = null;

        try
        {
            var opened = await MySqlGraphNativeProtectionRead
                .OpenRangeAsync(
                    Frame,
                    table,
                    values,
                    locking,
                    cancellationToken,
                    alternative)
                .ConfigureAwait(false);

            protectionRead = opened.Read;

            if (opened.Index != index)
            {
                throw Unsupported("The actual source guard changed before its protected native read.");
            }

            while (await protectionRead
                .ReadNativeAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                // WHY: Every protected physical row is search work even when a later EF
                // participation predicate excludes it; the scanned population is never retained.
                Frame.Execution.AcquireTransition();
                Frame.Execution.Checkpoint(cancellationToken);
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(Frame.Boundary, protectionRead, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        var completed = protectionRead ?? throw Invariant("The native physical protection reader is absent.");

        if (Descriptor.Sources.Any(source => ReferenceEquals(source.Metadata, table.Metadata)))
        {
            var locator = await completed
                .CompleteLocatorAsync(cancellationToken)
                .ConfigureAwait(false);

            RetainSourceLocator(table.Metadata, locator);
        }
        else
        {
            await completed
                .CompleteAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        Frame.Validate(cancellationToken);

        return completed;
    }

    private ValueTask<bool> AcceptLiteralsAsync(
        GraphKeyDescriptor key,
        GraphKeyValue value,
        CancellationToken cancellationToken
    ) => MatchLiteralPartsAsync(key, value.Split(key), cancellationToken);

    private ValueTask<bool> MatchLiteralPartsAsync(
        GraphKeyDescriptor key,
        IReadOnlyList<object?> components,
        CancellationToken cancellationToken
    ) => MySqlGraphNativeLiteralEquality.MatchAsync(Frame, key, components, cancellationToken);

    private async ValueTask<ProtectedRow> RequireNodeAsync(
        GraphSourceKey key,
        CancellationToken cancellationToken
    )
    {
        ProtectedRow? found = null;

        // WHY: RequireNodeAsync walks Descriptor.Sources in stored order, completing each native operation before
        // advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < Descriptor.Sources.Count; index++)
        {
            var source = Descriptor.Sources[index];

            if (source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode)
                || source.Key is not { } identity
                || !await AcceptLiteralsAsync(identity, key, cancellationToken)
                    .ConfigureAwait(false))
            {
                continue;
            }

            var values = KeyValues(source, identity, key);
            MySqlGraphNativeProtectionRead.Prefix? nativeAddress = null;

            if (TryRequireSourceScope(source) is null)
            {
                var table = SourceWitnesses.ModelTable(source.Metadata);
                var guardIndex = await MySqlGraphNativeIndexQualification
                    .QualifyIndexAsync(
                        Frame,
                        table,
                        values.Keys.ToArray(),
                        cancellationToken)
                    .ConfigureAwait(false);

                var completed = await DrainAsync(
                        table,
                        values,
                        null,
                        guardIndex,
                        cancellationToken,
                        MySqlGraphWriterLock.Share)
                    .ConfigureAwait(false);

                nativeAddress = completed
                    .RequireNativePrefix(Frame, table)
                    .Primary(Frame, table);
            }

            var row = await CaptureAsync(source, values, cancellationToken, nativeAddress)
                .ConfigureAwait(false);

            if (row is null)
            {
                continue;
            }

            if (found is not null
                && !await SamePhysicalAsync(found, row, cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Invariant("One canonical node identity resolves to different protected native principals.");
            }

            found ??= row;
        }

        return found
            ?? throw new GraphReferenceException(
                GraphReferenceRole.Node,
                "A required endpoint is absent from its protected current graph population.");
    }

    private Dictionary<IProperty, object?> KeyValues(
        GraphSourceDescriptor source,
        GraphKeyDescriptor key,
        GraphKeyValue value
    )
    {
        if (key.BindingKind is not GraphEndpointBindingKind.Direct)
        {
            throw Unsupported("A canonical principal must be protected through its own direct source mapping.");
        }

        var parts = value.Split(key);
        var values = ScopeValues(source);

        for (var index = 0; index < key.Components.Count; index++)
        {
            if (key.Components[index].Property is { } property)
            {
                values[property.Metadata] = parts[index];
            }
        }

        return values;
    }

    private ValueTask<ProtectedRow?> CaptureAsync(
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken,
        MySqlGraphNativeProtectionRead.Prefix? nativeAddress = null
    ) => CaptureRootAsync(
        source,
        BindCurrentAddress(source, values, nativeAddress),
        SourceCapturePhase.BeforeSource,
        cancellationToken);

    private ValueTask<ProtectedRow?> CaptureReadbackAsync(
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken,
        MySqlGraphNativeProtectionRead.Prefix? nativeAddress = null
    ) => CaptureRootAsync(
        source,
        BindCurrentAddress(source, values, nativeAddress),
        SourceCapturePhase.CurrentReadback,
        cancellationToken);

    private MySqlGraphWriterSourceQuery.BoundRoot BindCurrentAddress(
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?> values,
        MySqlGraphNativeProtectionRead.Prefix? nativeAddress = null
    )
    {
        IEnumerable<KeyValuePair<IProperty, object?>> address = values;

        if (nativeAddress is null
            && TryRequireSourceScope(source) is not null
            && source.GraphKey is { } graph)
        {
            var identity = MySqlGraphWriterSourceQuery.AddressProperties(source);

            // WHY: These entries originated in ScopeValues, not in the requested identity.
            // Their actual native scope is already captured; independent identity overlaps stay ANDed.
            address = values.Where(pair => graph.Properties.All(property =>
                    !ReferenceEquals(property.Metadata, pair.Key))
                || identity?.Contains(pair.Key) is true);
        }

        // WHY: This private dictionary and metadata filter stay unchanged while both aligned address arrays are built.
        // ReSharper disable once PossibleMultipleEnumeration
        var properties = address
            .Select(pair => pair.Key)
            .ToArray();

        // WHY: Re-read the same unchanged dictionary projection so operands keep their corresponding property order.
        // ReSharper disable once PossibleMultipleEnumeration
        var operands = address
            .Select(pair => pair.Value)
            .ToArray();

        return SourceWitnesses.BindAddress(
            source,
            properties,
            operands,
            MySqlGraphWriterLock.Share,
            _acquisitionKind is AcquisitionKind.Inspection or AcquisitionKind.Rebuild or AcquisitionKind.Online
                ? MaintenanceScope.RequiredProperties(source)
                : null,
            nativeAddress);
    }

    private async ValueTask<ProtectedRow?> CaptureRootAsync(
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        SourceCapturePhase phase,
        CancellationToken cancellationToken
    )
    {
        var transferred = false;
        Exception? primaryFailure = null;

        try
        {
            using var batch = await root
                .ReadAsync(Frame.Execution, 2, cancellationToken)
                .ConfigureAwait(false);

            if (batch is null)
            {
                return null;
            }

            if (batch.Count != 1)
            {
                throw Invariant("One complete logical address has multiple participating physical originals.");
            }

            if (phase is SourceCapturePhase.BeforeSource
                && SourceWitnesses.TryRequireGuardedRead(source) is { } read)
            {
                await ObserveSourceBeforeAsync(read, root, batch, cancellationToken)
                    .ConfigureAwait(false);
            }

            Frame.Execution.Retain(1);
            ProtectedRow row;
            var nativeReserved = false;

            try
            {
                var snapshot = new object?[root.Properties.Count];

                for (var index = 0; index < snapshot.Length; index++)
                {
                    snapshot[index] = root
                        .Properties[index]
                        .GetKeyValueComparer()
                        .Snapshot(batch[0][index]);
                }

                Dictionary<IProperty, object?>? nativeValues = null;
                var direct = source.Kind is GraphSourceKind.Edge
                    && MySqlGraphMutationGroup.Find(_binding) is { CaptureDirect: true } group
                    && ReferenceEquals(group.Scope.Binding.Descriptor, Descriptor);

                if (Descriptor.PrivateInstanceProofs is not null
                    || Descriptor.Sources.Any(candidate =>
                        candidate.PrivateProofs is not null || GraphPrivateProofSchema.HasMappedComponents(candidate))
                    || direct)
                {
                    var native = root.BorrowNativePage(batch);
                    var selected = (direct
                            ? GraphWorksetDescriptor
                                .NativeReadFields(Descriptor, source)
                                .Select(field => field.Origin)
                            : MySqlGraphSourceQuery
                                .Locator(source)
                                .Concat(source.Key?.Properties.Select(property => property.Metadata) ?? [])
                                .Concat(
                                    source
                                        .Roles
                                        .Where(role => role.Kind is GraphRoleKind.Version
                                            or GraphRoleKind.Incarnation)
                                        .SelectMany(role => role.Properties)
                                        .Select(property => property.Metadata)))
                        .Where(property => root.Properties.Contains(property))
                        .Distinct()
                        .ToArray();

                    nativeValues = new Dictionary<IProperty, object?>(selected.Length);
                    foreach (var property in selected)
                    {
                        nativeValues.Add(
                            property,
                            native.ProviderValue(0, property)
                                .Value);
                    }

                    Frame.Execution.Retain(1);
                    nativeReserved = true;
                }

                row = new ProtectedRow(source, root, snapshot, Frame.Execution, nativeValues);
                _rows.Add(row);
                transferred = true;
            }
            catch
            {
                Frame.Execution.Release(
                    nativeReserved
                        ? 2
                        : 1);

                throw;
            }

            return row;
        }
        catch (Exception primary)
        {
            primaryFailure = primary;

            throw;
        }
        finally
        {
            var failure = root.ReleaseReadPage(primaryFailure);

            if (!transferred)
            {
                var cleanup = GraphReadCleanup.Capture(root, null);

                if (cleanup is not null)
                {
                    failure = MySqlGraphMutationCleanup.Append(Frame.Boundary, failure, cleanup);
                }
            }

            if (!ReferenceEquals(failure, primaryFailure))
            {
                GraphReadCleanup.Throw(failure);
            }
        }
    }

    private async ValueTask ObserveSourceBeforeAsync(
        MySqlGraphNativeProofGuard.SourceRead read,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        MySqlGraphRows<object?[]> rows,
        CancellationToken cancellationToken
    )
    {
        var native = root.BorrowNativePage(rows);

        var page = await (_sourceGuard ?? throw Invariant("The actual protected source guard is absent."))
            .ObserveSourceBeforeAsync(
                read,
                [MySqlGraphHostDomainProtection.SourceAddress.FromNative(Frame, _binding, native, 0)],
                cancellationToken)
            .ConfigureAwait(false);

        Exception? failure = null;

        try
        {
            if (page.Count != 1
                || !page.Participates(0))
            {
                throw Invariant(
                    "The current participant has no membership under the captured ordinary source baseline.");
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        var cleanup = GraphReadCleanup.Capture(page, null);

        if (cleanup is not null)
        {
            failure = MySqlGraphMutationCleanup.Append(Frame.Boundary, failure, cleanup);
        }

        GraphReadCleanup.Throw(failure);
    }

    private ValueTask ObserveCanonicalPageAsync(
        CanonicalPrincipalRead purpose,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        MySqlGraphRows<object?[]>? rows,
        CancellationToken cancellationToken
    ) => ObserveCanonicalPageAsync(
        purpose,
        rows is null
            ? null
            : root.BorrowNativePage(rows),
        cancellationToken);

    private async ValueTask ObserveCanonicalPageAsync(
        CanonicalPrincipalRead purpose,
        MySqlGraphOrdinarySourceRead.Page? native,
        CancellationToken cancellationToken
    )
    {
        purpose.ValidateOwner(this);
        native?.RequireCurrent(Frame, purpose.Source);

        if (purpose.Proof is not { } proof)
        {
            return;
        }

        var addresses = Array.Empty<MySqlGraphHostDomainProtection.SourceAddress>();

        if (native is not null)
        {
            addresses = new MySqlGraphHostDomainProtection.SourceAddress[native.Count];

            for (var row = 0; row < native.Count; row++)
            {
                addresses[row] = MySqlGraphHostDomainProtection.SourceAddress.FromNative(Frame, _binding, native, row);
            }
        }

        var observed = await proof
            .Guard
            .ObserveCanonicalPrincipalBeforeAsync(proof, addresses, cancellationToken)
            .ConfigureAwait(false);

        Exception? failure = null;

        try
        {
            if (observed.Count != addresses.Length)
            {
                throw Invariant("The canonical principal page lost its original ordinary correspondence.");
            }

            for (var index = 0; index < observed.Count; index++)
            {
                if (!observed.Participates(index))
                {
                    throw Invariant("The current Host principal is absent under its original captured headers.");
                }
            }

            purpose.ValidateOwner(this);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        var cleanup = GraphReadCleanup.Capture(observed, null);

        if (cleanup is not null)
        {
            failure = MySqlGraphMutationCleanup.Append(Frame.Boundary, failure, cleanup);
        }

        GraphReadCleanup.Throw(failure);
    }

    private async ValueTask ObserveSourcePageAsync(
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        MySqlGraphRows<object?[]> rows,
        CancellationToken cancellationToken
    )
    {
        if (SourceWitnesses.TryRequireGuardedRead(source) is not { } read)
        {
            return;
        }

        read.ValidateOwner(this);
        var native = root.BorrowNativePage(rows);
        var addresses = new MySqlGraphHostDomainProtection.SourceAddress[rows.Count];

        for (var row = 0; row < rows.Count; row++)
        {
            addresses[row] = MySqlGraphHostDomainProtection.SourceAddress.FromNative(Frame, _binding, native, row);
        }

        var observed = await (_sourceGuard ?? throw Invariant("The actual source guard is absent."))
            .ObserveSourceBeforeAsync(read, addresses, cancellationToken)
            .ConfigureAwait(false);

        Exception? failure = null;

        try
        {
            if (observed.Count != rows.Count)
            {
                throw Invariant("The captured source page lost its complete current correspondence.");
            }

            for (var index = 0; index < rows.Count; index++)
            {
                if (!observed.Participates(index))
                {
                    throw Invariant("A current source row is absent from the captured ordinary source baseline.");
                }
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        var cleanup = GraphReadCleanup.Capture(observed, null);
        GraphReadCleanup.Throw(
            cleanup is null
                ? failure
                : MySqlGraphMutationCleanup.Append(Frame.Boundary, failure, cleanup));
    }

    private async ValueTask<bool> SamePhysicalAsync(
        ProtectedRow first,
        ProtectedRow second,
        CancellationToken cancellationToken
    )
    {
        var correspondence = MySqlGraphPhysicalIdentity.Correspondence(first.Source, second.Source);

        if (correspondence is null)
        {
            return false;
        }

        var table = SourceWitnesses.ModelTable(first.Source.Metadata);
        List<MySqlGraphParameter> parameters = [];
        var left = new Dictionary<IProperty, object?>();
        var right = new Dictionary<IProperty, object?>();

        // WHY: Ordinary and protected aliases now share the exact same complete native
        // primary-column correspondence. Current physical SQL and locks remain this reader's owner.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < correspondence.Count; index++)
        {
            var pair = correspondence[index];
            left.Add(pair.First, first.Value(pair.First));
            right.Add(pair.First, second.Value(pair.Second));
        }

        var sql = $$"""
            SELECT 1 FROM {{TableAddress(table)}} WHERE {{Match(table, left, parameters)}} AND
             {{Match(table, right, parameters)}} LOCK IN SHARE MODE
            """;

        var same = false;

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

            same = await reader
                .DbDataReader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(Frame.Boundary, reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);

        Frame.Validate(cancellationToken);

        return same;
    }

    /// <summary>Compares complete protected canonical nodes using actual current native column semantics.</summary>
    private async ValueTask<bool> SameNodeAsync(
        ProtectedRow first,
        ProtectedRow second,
        CancellationToken cancellationToken
    )
    {
        Validate();

        if (!_rows.Contains(first)
            || !_rows.Contains(second))
        {
            throw new InvalidOperationException("A node comparison requires this operation's actual protected rows.");
        }

        var left = SourceWitnesses.ModelTable(first.Source.Metadata);
        var right = SourceWitnesses.ModelTable(second.Source.Metadata);
        var firstKey = first.Source.Key!;
        var secondKey = second.Source.Key!;
        List<MySqlGraphParameter> parameters = [];
        var predicates = new List<string>(firstKey.Components.Count);

        if (firstKey.Components.Count != secondKey.Components.Count)
        {
            throw Invariant("Protected canonical node tuples have different complete shapes.");
        }

        // WHY: SameNodeAsync appends firstKey.Components entries directly in their existing traversal order.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < firstKey.Components.Count; index++)
        {
            predicates.Add(
                $$"""
                ({{
                    Component(firstKey.Components[index], left, "first")
                }} <=> {{
                    Component(secondKey.Components[index], right, "second")
                }})
                """);
        }

        var firstLocator = left.Metadata.FindPrimaryKey()!.Properties.ToDictionary(
            property => property,
            first.Value);

        var secondLocator = right.Metadata.FindPrimaryKey()!.Properties.ToDictionary(
            property => property,
            second.Value);

        var sql = $$"""
            SELECT {{string.Join(" AND ", predicates)}} FROM {{TableAddress(left)}} AS {{Quote("first")}} CROSS
             JOIN {{TableAddress(right)}} AS {{Quote("second")}} WHERE {{
                 Match(left, firstLocator, parameters, "first")
             }} AND {{
                 Match(right, secondLocator, parameters, "second")
             }} LOCK IN SHARE MODE
            """;

        var same = false;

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
                throw Invariant("A protected canonical node lost its current native principal.");
            }

            same = reader.DbDataReader.GetBoolean(0);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(Frame.Boundary, reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);

        Frame.Validate(cancellationToken);

        return same;

        string Component(
            GraphKeyComponentDescriptor component,
            MySqlGraphMutationTable table,
            string alias
        )
        {
            if (component.Property is { } property)
            {
                return $$"""{{Quote(alias)}}.{{Column(table, property.Metadata)}}""";
            }

            var mappings = _binding.Context.GetService<IRelationalTypeMappingSource>();
            var mapping = MySqlGraphProjection.NativeMapping(component, mappings);
            var name = "canonical" + parameters.Count.ToString(CultureInfo.InvariantCulture);
            parameters.Add(new MySqlGraphParameter(name, mapping, component.Literal!.Value, false));

            return $$"""
                @{{name}}{{
                    (component.NativeValue is { ProviderClrType: var provider, Collation: { } collation }
                        && provider == typeof(string)
                            ? $$""" COLLATE {{Quote(collation)}}"""
                            : string.Empty)
                }}
                """;
        }
    }
}
