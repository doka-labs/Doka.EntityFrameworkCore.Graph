namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphWriteProtection
{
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
                var snapshot = Snapshot(root, batch);
                var nativeValues = NativeValues(source, root, batch);

                if (nativeValues is not null)
                {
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

    // WHY: Mapped column values carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
    // object.
    private static object?[] Snapshot(
        MySqlGraphWriterSourceQuery.BoundRoot root,
        MySqlGraphRows<object?[]> batch
    )
    {
        var snapshot = new object?[root.Properties.Count];

        for (var index = 0; index < snapshot.Length; index++)
        {
            snapshot[index] = root
                .Properties[index]
                .GetKeyValueComparer()
                .Snapshot(batch[0][index]);
        }

        return snapshot;
    }

    // WHY: Mapped column values carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>
    /// Reads the native provider values a private proof or direct capture needs; null when none is needed.
    /// </summary>
    private Dictionary<IProperty, object?>? NativeValues(
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        MySqlGraphRows<object?[]> batch
    )
    {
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

            var nativeValues = new Dictionary<IProperty, object?>(selected.Length);
            foreach (var property in selected)
            {
                nativeValues.Add(
                    property,
                    native.ProviderValue(0, property)
                        .Value);
            }

            return nativeValues;
        }

        return null;
    }
}
