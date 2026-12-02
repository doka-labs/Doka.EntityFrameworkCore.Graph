namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Acquires and captures Host-save protection using the existing closed domain and native frame.</summary>
internal sealed partial class MySqlGraphWriteProtection
{
    /// <summary>Acquires the actual retained-generation envelope for one coordinated Host transition.</summary>
    internal static ValueTask<MySqlGraphWriteProtection> HostAsync(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphInstanceKey graphKey,
        object operation,
        MySqlGraphNativeProofGuard? sourceGuard,
        CancellationToken cancellationToken
    ) => HostAsync(
        frame,
        binding,
        graphKey,
        operation,
        sourceGuard,
        null,
        cancellationToken);

    /// <summary>Preserves missing-owner range protection for one instance inserted by this exact Host save.</summary>
    internal static ValueTask<MySqlGraphWriteProtection> HostAsync(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphInstanceKey graphKey,
        object operation,
        MySqlGraphNativeProofGuard? sourceGuard,
        MySqlGraphPendingInstance? pendingInstance,
        CancellationToken cancellationToken
    )
    {
        frame.RequireHostBinding(binding);
        pendingInstance?.Validate(binding, graphKey);

        return CreateAsync(
            frame,
            binding,
            graphKey,
            operation,
            AcquisitionKind.Host,
            cancellationToken,
            sourceGuard,
            pendingInstance: pendingInstance);
    }

    /// <summary>Retains a genuine missing scope point after an admitted new instance insert.</summary>
    /// <remarks>No header, generation or coverage is created; initialization remains an explicit rebuild.</remarks>
    internal static async ValueTask<MySqlGraphWriteProtection> UninitializedHostAsync(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphInstanceKey graphKey,
        object operation,
        CancellationToken cancellationToken
    )
    {
        frame.RequireHostBinding(binding);
        binding.ValidateReferenceAddress();

        if (!binding.Descriptor.GraphKeyType.IsInstanceOfType(graphKey.UntypedValue)
            || binding.Descriptor.Adjacency is null
            || binding.Descriptor.HostReadProofs.Count != 0)
        {
            throw Invariant("New-instance admission requires its actual adjacency-only final graph key.");
        }

        var protection = new MySqlGraphWriteProtection(frame, binding, graphKey, operation, AcquisitionKind.Host);

        try
        {
            await protection
                .RequireRangeIsolationAsync(cancellationToken)
                .ConfigureAwait(false);

            var table = protection._tables[GraphAdjacencyTableRole.Scope];
            var values = protection.ScopeValues(table);
            var index = await MySqlGraphNativeIndexQualification
                .QualifyIndexAsync(
                    protection.Frame,
                    table,
                    values.Keys.ToArray(),
                    cancellationToken)
                .ConfigureAwait(false);

            if (index is not "PRIMARY")
            {
                throw Invariant("The new instance's missing scope requires its actual primary index.");
            }

            using var header = await protection
                .ReadSingleAsync(table, values, update: true, cancellationToken)
                .ConfigureAwait(false);

            await MySqlGraphNativeIndexQualification
                .EnsureHeaderUniqueAsync(
                    protection.Frame,
                    table,
                    cancellationToken)
                .ConfigureAwait(false);

            if (header is not null)
            {
                throw Invariant("An admitted new instance cannot bypass an existing adjacency scope.");
            }

            protection.Validate();

            return protection;
        }
        catch (Exception primary)
        {
            var cleanup = GraphReadCleanup.Capture(protection, null);
            GraphReadCleanup.Throw(
                cleanup is null
                    ? primary
                    : MySqlGraphMutationCleanup.Append(frame.Boundary, primary, cleanup));

            throw;
        }
    }

    /// <summary>Captures a genuine current source point under its complete native physical key.</summary>
    /// <remarks>Host points extend only this owner; copied tracker values never become source witnesses.</remarks>
    internal async ValueTask<ProtectedRow?> CaptureHostPointAsync(
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?> address,
        bool before,
        CancellationToken cancellationToken
    )
    {
        Validate();

        if (_acquisitionKind is not AcquisitionKind.Host)
        {
            throw Invariant("Host point capture requires its dedicated transition protection.");
        }

        var table = SourceWitnesses.ModelTable(source.Metadata);
        var index = await MySqlGraphNativeIndexQualification
            .QualifyIndexAsync(
                Frame,
                table,
                address.Keys.ToArray(),
                cancellationToken)
            .ConfigureAwait(false);

        var read = await DrainAsync(table, address, null, index, cancellationToken)
            .ConfigureAwait(false);

        var native = read.RequireNativePrefix(Frame, table);
        var row = await CaptureRootAsync(
                source,
                BindCurrentAddress(source, address, native.Primary(Frame, table)),
                before
                    ? SourceCapturePhase.BeforeSource
                    : SourceCapturePhase.CurrentReadback,
                cancellationToken)
            .ConfigureAwait(false);

        if (row is not null
            && source.Kind is GraphSourceKind.Edge)
        {
            // WHY: The key is the actual owned row array, not a caller-supplied address. Multiple
            // Host originals share one generation envelope without weakening local writer witnesses.
            (_hostOriginalAddresses ??= new Dictionary<object?[], OriginalAddress>(ReferenceEqualityComparer.Instance))
                .Add(
                    row.Values,
                    new OriginalAddress(
                        table,
                        address.ToDictionary(pair => pair.Key, pair => pair.Value),
                        null,
                        native));

            if (before)
            {
                _originals.Add(row);
            }
        }

        return row;
    }

    /// <summary>Enumerates only originals incident to one actual protected node, retaining native gap locks.</summary>
    internal async ValueTask<IReadOnlyList<(GraphSourceDescriptor Source, Dictionary<IProperty, object?> Address)>>
        CaptureHostIncidentAddressesAsync(
            ProtectedRow node,
            CancellationToken cancellationToken
        )
    {
        Validate();

        if (_acquisitionKind is not AcquisitionKind.Host
            || !_rows.Contains(node)
            || node.Source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode))
        {
            throw Invariant("Incident Host capture requires this protection's genuine node witness.");
        }

        List<(GraphSourceDescriptor, Dictionary<IProperty, object?>)> result = [];

        // WHY: CaptureHostIncidentAddressesAsync walks Descriptor.Sources in stored order, completing each native
        // operation before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < Descriptor.Sources.Count; sourceIndex++)
        {
            var source = Descriptor.Sources[sourceIndex];

            if (source.Kind is not GraphSourceKind.Edge)
            {
                continue;
            }

            for (var side = 0; side < 2; side++)
            {
                var endpoint = side == 0
                    ? source.SourceKey!
                    : source.TargetKey!;

                if (!await CanAddressEndpointAsync(endpoint, node, cancellationToken)
                    .ConfigureAwait(false))
                {
                    continue;
                }

                var address = ScopeValues(source);
                AddEndpointValues(address, endpoint, node);
                await CaptureHostAddressesAsync(source, address, result, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        return result;
    }

    /// <summary>Captures a genuinely declared dependency impact domain, not the whole graph after every save.</summary>
    internal async ValueTask<IReadOnlyList<(GraphSourceDescriptor Source, Dictionary<IProperty, object?> Address)>>
        CaptureHostDomainAddressesAsync(
            GraphSourceDescriptor source,
            CancellationToken cancellationToken
        )
    {
        Validate();

        if (_acquisitionKind is not AcquisitionKind.Host
            || _sourceGuard is null)
        {
            throw Invariant("A nonlocal Host impact requires its actual declared proof-domain protection.");
        }

        List<(GraphSourceDescriptor, Dictionary<IProperty, object?>)> result = [];
        await CaptureHostAddressesAsync(source, ScopeValues(source), result, cancellationToken)
            .ConfigureAwait(false);

        return result;
    }

    /// <summary>Captures one structurally changed instance's originals under its actual owned point.</summary>
    internal async ValueTask<IReadOnlyList<(GraphSourceDescriptor Source, Dictionary<IProperty, object?> Address)>>
        CaptureHostInstanceAddressesAsync(
            ProtectedRow instance,
            GraphSourceDescriptor source,
            CancellationToken cancellationToken
        )
    {
        Validate();

        if (_acquisitionKind is not AcquisitionKind.Host
            || instance.Source.Kind is not GraphSourceKind.Instance
            || _rows.All(row => !(ReferenceEquals(row.Root, instance.Root)
                && ReferenceEquals(row.Values, instance.Values))))
        {
            throw Invariant("A structural instance impact requires its actual owned before point.");
        }

        List<(GraphSourceDescriptor, Dictionary<IProperty, object?>)> result = [];
        await CaptureHostAddressesAsync(
                source,
                ScopeValues(source),
                result,
                cancellationToken,
                Descriptor.FixedInstanceKey is not null)
            .ConfigureAwait(false);

        return result;
    }

    private async Task CaptureHostAddressesAsync(
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?> address,
        List<(GraphSourceDescriptor, Dictionary<IProperty, object?>)> result,
        CancellationToken cancellationToken,
        bool fixedInstance = false
    )
    {
        MySqlGraphNativeProtectionRead.Prefix? native = null;
        var table = SourceWitnesses.ModelTable(source.Metadata);

        if (address.Count != 0)
        {
            var index = await MySqlGraphNativeIndexQualification
                .QualifyIndexAsync(
                    Frame,
                    table,
                    address.Keys.ToArray(),
                    cancellationToken)
                .ConfigureAwait(false);

            var read = await DrainAsync(table, address, null, index, cancellationToken)
                .ConfigureAwait(false);

            native = read
                .RequireNativePrefix(Frame, table)
                .Primary(Frame, table);
        }
        else if (_sourceGuard is null
            && !fixedInstance)
        {
            throw Invariant("An inherited Host impact needs the captured complete native domain guard.");
        }

        var purpose = new HostRangeRead(
            this,
            source,
            address,
            native,
            SourceWitnesses.TryRequireGuardedRead(source));

        // WHY: Only this actual capture publishes the purpose. A copied address/native prefix
        // cannot manufacture a reusable range capability outside the owning capture lifetime.
        _hostRange = purpose;

        try
        {
            using var root = MySqlGraphWriterSourceQuery.BindHostRange(purpose);

            while (true)
            {
                using var rows = await root
                    .ReadAsync(Frame.Execution, 128, cancellationToken)
                    .ConfigureAwait(false);

                if (rows is null)
                {
                    break;
                }

                var locator = source.Metadata.FindPrimaryKey()!.Properties;

                for (var row = 0; row < rows.Count; row++)
                {
                    Frame.Execution.Retain(1);
                    _hostAddressReservations++;
                    var point = new Dictionary<IProperty, object?>(locator.Count);

                    // WHY: CaptureHostAddressesAsync appends locator entries directly in their existing traversal
                    // order.
                    // ReSharper disable once ForCanBeConvertedToForeach
                    for (var column = 0; column < locator.Count; column++)
                    {
                        var property = locator[column];
                        point.Add(
                            property,
                            property
                                .GetKeyValueComparer()
                                .Snapshot(root.Value(rows[row], property)));
                    }

                    result.Add((source, point));
                }
            }
        }
        finally
        {
            _hostRange = null;
        }
    }
}
