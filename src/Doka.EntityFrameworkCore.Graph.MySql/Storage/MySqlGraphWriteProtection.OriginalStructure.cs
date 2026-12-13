namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphWriteProtection
{
    // WHY: ResolveOriginalsAsync already validated the directed orientation for these exact
    // locked principals. A distinct request, alias or mapping cannot borrow it.
    private bool HasJournalAddress => IsJournalChild
        && _addressKind is EdgeKind.Directed
        && _addressFrom is not null
        && _addressTo is not null
        && ReferenceEquals(_addressFrom, From)
        && ReferenceEquals(_addressTo, To);

    private bool IsVerifiedJournalOriginal(
        ProtectedRow original
    ) => HasJournalAddress
        && (ReferenceEquals(_verifiedInsertion, original)
            || (_originals.Count == 1 && ReferenceEquals(_originals[0], original)));

    /// <summary>
    /// Checks a creation or existing original claim through the same qualified native node authority.
    /// </summary>
    internal async Task RequireClaimedStructureAsync(
        ProtectedRow? existing,
        EdgeKind kind,
        CancellationToken cancellationToken
    )
    {
        Validate();
        var from = From ?? throw Invariant("The addition has no protected claimed source.");
        var to = To ?? throw Invariant("The addition has no protected claimed target.");

        if (kind is EdgeKind.Directed
            && (existing is null
                ? HasJournalAddress
                : IsVerifiedJournalOriginal(existing)))
        {
            Frame.Validate(cancellationToken);

            return;
        }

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
    internal async Task RequireOriginalAddressAsync(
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

    private async Task RetainOriginalAsync(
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
}
