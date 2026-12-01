namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWriteProtection
{
    private async Task ObserveSourceBeforeAsync(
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

    private Task ObserveCanonicalPageAsync(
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

    private async Task ObserveCanonicalPageAsync(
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

    private async Task ObserveSourcePageAsync(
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
}
