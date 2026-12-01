namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
internal sealed partial class MySqlGraphWriteProtection
{
    private LifecycleEvidence? _lifecycle;

    /// <summary>Gets this operation's lazily owned node-transition evidence and proof validation.</summary>
    internal LifecycleEvidence Lifecycle
    {
        get
        {
            Validate();

            return _lifecycle ??= new LifecycleEvidence(this);
        }
    }

    /// <summary>Keys a genuine stored row within this actual native owner and declared decoder occurrence.</summary>
    internal MySqlGraphStoredRowIdentity LifecycleStoredIdentity(
        ProtectedRow row
    )
    {
        Validate();
        var occurrence = -1;

        for (var index = 0; index < Descriptor.Sources.Count; index++)
        {
            if (ReferenceEquals(Descriptor.Sources[index], row.Source))
            {
                occurrence = index;

                break;
            }
        }

        if (occurrence < 0
            || !_rows.Contains(row))
        {
            throw Invariant("A stored lifecycle representative must belong to this actual protected source.");
        }

        if (row.Source.Kind is GraphSourceKind.Edge
            && Descriptor.Adjacency is { } adjacency)
        {
            var decoder = adjacency.Originals.Single(value => value.SourcePaths.Contains(
                row.Source.Path,
                StringComparer.Ordinal));

            occurrence = -1 - decoder.Slot;
        }

        return MySqlGraphStoredRowIdentity.Create(this, occurrence, row.Source, row);
    }

    /// <summary>Requires actual instance-source withdrawal while permitting retained Host history rows.</summary>
    internal Task RequireLifecycleInstanceAbsentAsync(
        CancellationToken cancellationToken
    ) => RequireInstanceAbsentAsync(true, cancellationToken);

    /// <summary>
    /// Requires actual instance-source withdrawal after the proof guard verified its owners; the guard admits no
    /// further guarded reads, so this readback binds the ordinary share-locked scope.
    /// </summary>
    internal Task RequireVerifiedInstanceAbsentAsync(
        CancellationToken cancellationToken
    ) => RequireInstanceAbsentAsync(false, cancellationToken);

    private async Task RequireInstanceAbsentAsync(
        bool guarded,
        CancellationToken cancellationToken
    )
    {
        Validate();

        // WHY: RequireInstanceAbsentAsync walks Descriptor.Sources in stored order, completing each native operation
        // before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < Descriptor.Sources.Count; index++)
        {
            var source = Descriptor.Sources[index];

            if (source.Kind is not GraphSourceKind.Instance)
            {
                continue;
            }

            var root = guarded
                ? SourceWitnesses.BindScope(source, MySqlGraphWriterLock.Share)
                : MySqlGraphWriterSourceQuery.BindScope(this, source, MySqlGraphWriterLock.Share);

            var current = await CaptureRootAsync(
                    source,
                    root,
                    SourceCapturePhase.CurrentReadback,
                    cancellationToken)
                .ConfigureAwait(false);

            if (current is not null)
            {
                throw Invariant("The lifecycle callback left an authoritative instance source participating.");
            }
        }
    }

    /// <summary>Finds a node through every actual mapped population using complete native identity.</summary>
    internal async ValueTask<ProtectedRow?> LifecycleNodeAsync(
        GraphSourceKey key,
        bool before,
        CancellationToken cancellationToken
    )
    {
        Validate();
        ProtectedRow? found = null;

        // WHY: LifecycleNodeAsync walks Descriptor.Sources in stored order, completing each native operation before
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

            var address = KeyValues(source, identity, key);
            var row = before && _tables.ContainsKey(GraphAdjacencyTableRole.CompactNode)
                ? await Lifecycle
                    .CaptureBeforePointAsync(source, address, cancellationToken)
                    .ConfigureAwait(false)
                : await CaptureHostPointAsync(source, address, before, cancellationToken)
                    .ConfigureAwait(false);

            if (row is null)
            {
                continue;
            }

            if (found is not null
                && !await SamePhysicalAsync(found, row, cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Invariant("A lifecycle node identity resolves to multiple physical principals.");
            }

            found ??= row;
        }

        return found;
    }

    /// <summary>Binds a legal participation-source creation without treating Host population as ownership.</summary>
    internal async ValueTask<IReadOnlyDictionary<IProperty, object?>?> LifecycleNodeValuesAsync(
        GraphSourceDescriptor source,
        GraphSourceKey key,
        CancellationToken cancellationToken
    )
    {
        Validate();

        if (source.Kind is not GraphSourceKind.Node
            || source.Key is not { } identity
            || !await AcceptLiteralsAsync(identity, key, cancellationToken)
                .ConfigureAwait(false))
        {
            return null;
        }

        // WHY: Point acquisition includes an absent node's native gap before insertion. The
        // creation address comes from the same canonical coordinate binding as presence checks.
        var values = KeyValues(source, identity, key);
        _ = await CaptureHostPointAsync(source, values, before: true, cancellationToken)
            .ConfigureAwait(false);

        return values;
    }

    /// <summary>Captures each distinct actual original incident to an already protected node.</summary>
    internal async ValueTask<IReadOnlyList<ProtectedRow>> LifecycleIncidentAsync(
        ProtectedRow node,
        CancellationToken cancellationToken
    )
    {
        var addresses = await CaptureHostIncidentAddressesAsync(node, cancellationToken)
            .ConfigureAwait(false);

        return await LifecycleCaptureAsync(addresses, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Captures the actual current rows of one lifecycle source under its complete instance range.</summary>
    internal async ValueTask<IReadOnlyList<ProtectedRow>> LifecycleSourceAsync(
        GraphSourceDescriptor source,
        CancellationToken cancellationToken
    ) => await LifecycleSourceAsync(source, true, cancellationToken)
        .ConfigureAwait(false);

    /// <summary>Re-reads the actual bounded impact source without manufacturing a before-effect observation.</summary>
    internal async ValueTask<IReadOnlyList<ProtectedRow>> LifecycleSourceAsync(
        GraphSourceDescriptor source,
        bool before,
        CancellationToken cancellationToken
    )
    {
        Validate();
        List<(GraphSourceDescriptor, Dictionary<IProperty, object?>)> addresses = [];
        await CaptureHostAddressesAsync(
                source,
                ScopeValues(source),
                addresses,
                cancellationToken,
                Descriptor.FixedInstanceKey is not null)
            .ConfigureAwait(false);

        return await LifecycleCaptureAsync(addresses, cancellationToken, before)
            .ConfigureAwait(false);
    }

    /// <summary>Re-evaluates incident source admission after one protected node data write.</summary>
    internal async ValueTask<IReadOnlyList<ProtectedRow>> LifecycleCurrentIncidentAsync(
        ProtectedRow node,
        CancellationToken cancellationToken
    )
    {
        var addresses = await CaptureHostIncidentAddressesAsync(node, cancellationToken)
            .ConfigureAwait(false);

        return await LifecycleCaptureAsync(addresses, cancellationToken, false)
            .ConfigureAwait(false);
    }

    private async ValueTask<IReadOnlyList<ProtectedRow>> LifecycleCaptureAsync(
        IReadOnlyList<(GraphSourceDescriptor Source, Dictionary<IProperty, object?> Address)> addresses,
        CancellationToken cancellationToken,
        bool before = true
    )
    {
        var rows = new List<ProtectedRow>(addresses.Count);
        var stored = new HashSet<MySqlGraphStoredRowIdentity>();

        // WHY: LifecycleCaptureAsync walks addresses in stored order, completing each native operation before
        // advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < addresses.Count; index++)
        {
            var entry = addresses[index];
            var row = await CaptureHostPointAsync(entry.Source, entry.Address, before, cancellationToken)
                    .ConfigureAwait(false)
                ?? throw Invariant("A protected lifecycle range lost an addressed current row.");

            if (stored.Add(LifecycleStoredIdentity(row)))
            {
                rows.Add(row);
            }
        }

        return rows;
    }

    /// <summary>Verifies physical withdrawal at the captured complete locator after actual native DML.</summary>
    internal async Task RequireLifecycleDeletedAsync(
        ProtectedRow row,
        CancellationToken cancellationToken
    )
    {
        Validate();
        var table = SourceWitnesses.ModelTable(row.Source.Metadata);
        var values = LifecycleAddress(row);
        List<MySqlGraphParameter> parameters = [];
        var predicate = table.Match(values, parameters);
        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            reader = await MySqlGraphCommand
                .ReadAsync(
                    Frame.Lease,
                    Frame.Execution,
                    $$"""SELECT 1 FROM {{table.Address}} WHERE {{predicate}} LOCK IN SHARE MODE""",
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            if (await reader
                .DbDataReader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                Frame.Execution.AcquireTransition();

                throw Invariant("The actual lifecycle row survived its claimed physical removal.");
            }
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

    /// <summary>Returns only the actual captured row's full physical locator.</summary>
    internal Dictionary<IProperty, object?> LifecycleAddress(
        ProtectedRow row
    )
    {
        Validate();

        if (!_rows.Contains(row))
        {
            throw Invariant("A lifecycle locator requires this protection's actual row.");
        }

        var locator = MySqlGraphSourceQuery.Locator(row.Source);
        var result = new Dictionary<IProperty, object?>(locator.Count);

        // WHY: LifecycleAddress appends locator entries directly in their existing traversal order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < locator.Count; index++)
        {
            result.Add(locator[index], row.Value(locator[index]));
        }

        return result;
    }
}
