namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphWriteProtection
{
    /// <summary>
    /// Checks the actual source operand without validating rows or recursively entering a source read.
    /// </summary>
    internal void ValidateSourceOperand(

        // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
        MySqlGraphMutationScope frame
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_invalidated
            || !ReferenceEquals(frame, Frame)
            || !ReferenceEquals(_boundary, Frame.Boundary)
            || (_sourceGuard is null
                && _acquisitionKind is not AcquisitionKind.Host
                && !ReferenceEquals(_binding, Frame.Binding))
            || !ReferenceEquals(_binding.Context, Frame.Lease.Context))
        {
            throw new InvalidOperationException("The native write protection is no longer valid for this frame.");
        }

        if (_sourceGuard is not null
            || _acquisitionKind is AcquisitionKind.Host)
        {
            Frame.RequireHostBinding(_binding);
        }

        _binding.Validate();
        Frame.Validate(Frame.Execution.CancellationToken);
    }

    /// <summary>Rejects source authority retrofitted by another guard or after an unguarded acquisition.</summary>
    internal void ValidateSourceGuard(

        // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
        MySqlGraphMutationScope frame,
        MySqlGraphNativeProofGuard guard
    )
    {
        ValidateSourceOperand(frame);

        if (!ReferenceEquals(_sourceGuard, guard))
        {
            throw new InvalidOperationException(
                "The source capability does not belong to the guard selected before this operation's acquisition.");
        }
    }

    /// <summary>Prepares the declared source's native locator under this frame.</summary>
    internal Task EnsureSourceLocatorAsync(
        GraphSourceDescriptor source,
        CancellationToken cancellationToken
    ) => SourceWitnesses.EnsureSourceLocatorAsync(source, cancellationToken);

    /// <summary>Prepares source columns before publishing page or membership queries.</summary>
    internal Task EnsureSourceReadBasisAsync(
        GraphSourceDescriptor source,
        CancellationToken cancellationToken
    ) => SourceWitnesses.EnsureSourceReadBasisAsync(source, cancellationToken);

    /// <summary>Requires held post-MDL source facts without issuing another catalog read.</summary>
    private void RequireSourceReadBasis(
        GraphSourceDescriptor source
    ) => SourceWitnesses.RequireSourceReadBasis(source);

    /// <summary>Borrows the current native columns of this declared source.</summary>
    internal MySqlGraphNativeColumnFacts.ProtectedColumns? RequireSourceColumns(
        GraphSourceDescriptor source
    ) => SourceWitnesses.RequireSourceColumns(source);

    /// <summary>Requires this frame's complete-primary locator certificate.</summary>
    internal MySqlGraphNativeLocator RequireSourceLocator(
        GraphSourceDescriptor source
    ) => SourceWitnesses.RequireSourceLocator(source);

    /// <summary>Borrows this declared source's complete scoped native acquisition when available.</summary>
    internal MySqlGraphNativeProtectionRead.Prefix? TryRequireSourceScope(
        GraphSourceDescriptor source
    ) => SourceWitnesses.TryRequireSourceScope(source);

    private void RetainSourceLocator(
        IEntityType metadata,
        MySqlGraphNativeLocator locator
    ) => SourceWitnesses.RetainSourceLocator(metadata, locator);

    private void RequireDeclaredSource(
        GraphSourceDescriptor source
    )
    {
        if (Descriptor.Sources.All(candidate => !ReferenceEquals(candidate, source)))
        {
            throw Invariant("The source locator belongs to another graph definition.");
        }
    }

    /// <summary>Bootstraps a real current scope or point before any metadata-only certificate is allowed.</summary>
    internal static async ValueTask<(MySqlGraphNativeLocator Locator, MySqlGraphNativeProtectionRead.Prefix Prefix)>
        AcquireCurrentLocatorAsync(
            MySqlGraphMutationScope frame,
            MySqlGraphMutationTable table,
            IReadOnlyDictionary<IProperty, object?> values,
            MySqlGraphWriterLock locking,
            IReadOnlyList<MySqlGraphNativeProtectionRead.Comparison> comparisons,
            CancellationToken cancellationToken
        )
    {
        await RequireRangeIsolationAsync(frame, frame.Binding, cancellationToken)
            .ConfigureAwait(false);

        MySqlGraphNativeProtectionRead? read = null;
        MySqlGraphNativeLocator? locator = null;
        Exception? failure = null;
        var mismatch = false;

        try
        {
            var opened = await MySqlGraphNativeProtectionRead
                .OpenRangeAsync(
                    frame,
                    table,
                    values,
                    locking,
                    cancellationToken,
                    comparisons: comparisons)
                .ConfigureAwait(false);

            read = opened.Read;
            var native = read.RequireNativeReader();
            var projection = RequireProjection(native, table, locking, comparisons.Count);

            while (await read
                .ReadNativeAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                frame.Execution.AcquireTransition();
                frame.Validate(cancellationToken);

                mismatch |= HasMismatch(native, projection, comparisons.Count);
            }

            if (await read
                .NextNativeResultAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invariant("The actual first current-source read returned another native result.");
            }

            frame.Validate(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(frame.Boundary, read, failure)
            .ConfigureAwait(false);

        if (failure is null)
        {
            try
            {
                locator = await (read ?? throw Invariant("The first current-source producer is absent."))
                    .CompleteLocatorAsync(cancellationToken)
                    .ConfigureAwait(false);

                locator.RequireCurrent(frame, table);

                if (mismatch)
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.InvalidRequest,
                        "The native source address contradicts its actual graph scope.");
                }
            }
            catch (Exception validation)
            {
                failure = validation;
            }
        }

        GraphReadCleanup.Throw(failure);

        return (locator ?? throw Invariant("The first current-source locator was not completed."),
            (read ?? throw Invariant("The first current-source producer is absent."))
            .RequireNativePrefix(frame, table));
    }

    private static int RequireProjection(
        MySqlDataReader native,
        MySqlGraphMutationTable table,
        MySqlGraphWriterLock locking,
        int comparisons
    )
    {
        var projection = locking is MySqlGraphWriterLock.Share
            ? table.Properties.Length
            : 1;

        if (native.FieldCount != projection + comparisons)
        {
            throw Invariant("The actual first current-source read lost its closed native projection.");
        }

        return projection;
    }

    private static bool HasMismatch(
        MySqlDataReader native,
        int projection,
        int comparisons
    )
    {
        var mismatch = false;

        for (var comparison = 0; comparison < comparisons; comparison++)
        {
            mismatch |= !native.GetBoolean(projection + comparison);
        }

        return mismatch;
    }

    /// <summary>Touches only actual table metadata after a genuine first InnoDB marker already exists.</summary>
    internal static async ValueTask<MySqlGraphNativeLocator> AcquireMetadataLocatorAsync(
        MySqlGraphMutationScope frame,
        MySqlGraphMutationTable table,
        CancellationToken cancellationToken
    )
    {
        MySqlGraphNativeProtectionRead? read = null;
        MySqlGraphNativeLocator? locator = null;
        Exception? failure = null;

        try
        {
            read = await MySqlGraphNativeProtectionRead
                .OpenLocatorMetadataAsync(frame, table, cancellationToken)
                .ConfigureAwait(false);

            var native = read.RequireNativeReader();

            if (native.FieldCount != 1
                || await read
                    .ReadNativeAsync(cancellationToken)
                    .ConfigureAwait(false)
                || await read
                    .NextNativeResultAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Invariant("The metadata-only source locator returned an unexpected native result.");
            }

            frame.Validate(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(frame.Boundary, read, failure)
            .ConfigureAwait(false);

        if (failure is null)
        {
            try
            {
                locator = await (read ?? throw Invariant("The source metadata producer is absent."))
                    .CompleteLocatorAsync(Array.Empty<IProperty>(), "PRIMARY", cancellationToken)
                    .ConfigureAwait(false);

                locator.RequireCurrent(frame, table);
            }
            catch (Exception validation)
            {
                failure = validation;
            }
        }

        GraphReadCleanup.Throw(failure);

        return locator ?? throw Invariant("The actual source locator was not completed.");
    }
}
