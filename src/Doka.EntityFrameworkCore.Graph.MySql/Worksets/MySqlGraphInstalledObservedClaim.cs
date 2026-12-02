namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Owns one installed observed operation after its genuine native claim, never a schema certificate.</summary>
internal sealed class MySqlGraphInstalledObservedClaim : IAsyncDisposable
{
    private readonly MySqlGraphWorksetContext _context;
    private readonly string _owner;
    private readonly string _ownerOperation;
    private readonly string _rowOperation;
    private bool _claimed;
    private bool _disposed;
    private bool _uncertain;

    private MySqlGraphInstalledObservedClaim(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphInstalledObservedLayout storage,
        Guid operationId,
        MySqlGraphWorksetContext context
    )
    {
        Frame = frame;
        Binding = binding;
        Storage = storage;
        OperationId = operationId;
        _context = context;
        var sql = binding.Context.GetService<ISqlGenerationHelper>();
        var owner = new MySqlGraphMutationTable(storage.Owner, sql);
        var rows = new MySqlGraphMutationTable(storage.Rows, sql);
        _owner = owner.Address;
        Address = rows.Address;
        _ownerOperation = owner.Column(storage.OwnerOperationId);
        _rowOperation = rows.Column(storage.RowOperationId);
    }

    private MySqlGraphMutationScope Frame { get; }
    private GraphBinding Binding { get; }
    internal GraphInstalledObservedLayout Storage { get; }
    private Guid OperationId { get; }
    internal string Address { get; }

    /// <summary>
    /// Deletes only the exact owned operation, retaining uncertain completion as a host-abort requirement.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Exception? failure = null;

        try
        {
            if (_claimed)
            {
                await RemoveAsync(Address, _rowOperation, Storage.RowOperationId, owner: false)
                    .ConfigureAwait(false);

                await RemoveAsync(_owner, _ownerOperation, Storage.OwnerOperationId, owner: true)
                    .ConfigureAwait(false);
            }

            if (_uncertain)
            {
                var unknown = new GraphQueryException(
                    GraphQueryFailureReason.CleanupRequiresHostAbort,
                    "Installed observed ownership is unknown; the host must roll back the work unit.")
                {
                    Data = { ["RequiresHostAbort"] = true },
                };

                failure = MySqlGraphMutationCleanup.Append(Frame.Boundary, failure, unknown);
            }

            async ValueTask RemoveAsync(
                string table,
                string column,
                IProperty property,
                bool owner
            )
            {
                try
                {
                    var parameter = new MySqlGraphParameter(
                        "observedCleanup",
                        property.GetRelationalTypeMapping(),
                        OperationId,
                        false);

                    // WHY: The original operation may be canceled. Required deletion
                    // retains its Host/native command timeout without another timer.
                    var removed = await _context
                        .ExecuteCleanupAsync(
                            $$"""DELETE FROM {{table}} WHERE {{column}} = @observedCleanup""",
                            [parameter],
                            CancellationToken.None)
                        .ConfigureAwait(false);

                    if (owner && removed != 1)
                    {
                        throw Invalid("The installed observed owner changed before its exact native cleanup.");
                    }
                }
                catch (Exception secondary)
                {
                    // WHY: Sequentially awaited removals intentionally share the accumulated failure;
                    // copying it would lose earlier cleanup errors rather than improve lifetime safety.
                    // ReSharper disable once AccessToModifiedClosure
                    failure = MySqlGraphMutationCleanup.Append(Frame.Boundary, failure, secondary);
                }
            }
        }
        catch (Exception secondary)
        {
            failure = MySqlGraphMutationCleanup.Append(Frame.Boundary, failure, secondary);
        }

        _claimed = false;
        _uncertain = false;
        GraphReadCleanup.Throw(MySqlGraphMutationCleanup.Release(Frame.Boundary, Frame.Execution, 1, failure));
    }

    /// <summary>Allocates a declared operation owner without claiming rows or asserting native schema facts.</summary>
    internal static async ValueTask<MySqlGraphInstalledObservedClaim> CreatePendingAsync(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphInstalledObservedLayout storage,
        Guid operationId,
        CancellationToken cancellationToken
    )
    {
        var context = await MySqlGraphWorksetContext
            .BorrowAsync(frame, binding, cancellationToken)
            .ConfigureAwait(false);

        frame.Execution.Retain(1);

        try
        {
            var owner = new MySqlGraphInstalledObservedClaim(frame, binding, storage, operationId, context);
            owner.RequireDeclarationCurrent(frame, binding);

            return owner;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(MySqlGraphMutationCleanup.Release(frame.Boundary, frame.Execution, 1, primary));

            throw;
        }
    }

    /// <summary>Checks only the exact captured declaration and lease before native preparation.</summary>
    internal void RequireDeclarationCurrent(
        MySqlGraphMutationScope frame,
        GraphBinding binding
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!ReferenceEquals(frame, Frame)
            || !ReferenceEquals(binding, Binding))
        {
            throw Invalid("The pending installed operation belongs to another actual frame or captured binding.");
        }

        _context.RequireMutationOwner(frame, binding, CancellationToken.None);
        var actual = binding.Descriptor.Workset.InstalledObserved(Storage.Observed);

        if (!ReferenceEquals(actual.Owner, Storage.Owner)
            || !ReferenceEquals(actual.Rows, Storage.Rows)
            || !ReferenceEquals(actual.OwnerOperationId, Storage.OwnerOperationId)
            || !ReferenceEquals(actual.RowOperationId, Storage.RowOperationId)
            || !ReferenceEquals(actual.RowSequence, Storage.RowSequence)
            || !actual.StoredFields.SequenceEqual(Storage.StoredFields))
        {
            throw Invalid("The pending installed operation differs from its actual mapped storage declaration.");
        }
    }

    /// <summary>
    /// Claims only after actual native preparation; the completion receipt remains the ownership evidence.
    /// </summary>
    internal async Task ClaimAsync(
        MySqlGraphNativeColumnFacts.InstalledPreparation preparation,
        CancellationToken cancellationToken
    )
    {
        RequireDeclarationCurrent(Frame, Binding);
        preparation.RequireCurrent(Frame, Binding, this);

        if (_claimed || _uncertain)
        {
            throw Invalid("The installed observed operation already attempted its single owner claim.");
        }

        var parameter = new MySqlGraphParameter(
            "observedOperation",
            Storage.OwnerOperationId.GetRelationalTypeMapping(),
            OperationId,
            false);

        _uncertain = true;
        await _context
            .ExecuteAsync(
                $$"""INSERT INTO {{_owner}} ({{_ownerOperation}}) VALUES (@observedOperation)""",
                [parameter],

                // WHY: The native affected-row count must match the expected effect.
                // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
                affected =>
                {
                    if (affected != 1)
                    {
                        throw Invalid("The genuine installed observed claim did not insert exactly one owner row.");
                    }

                    _claimed = true;
                    _uncertain = false;
                },
                cancellationToken)
            .ConfigureAwait(false);

        preparation.RequireCurrent(Frame, Binding, this);
        RequireCurrent(Frame, Binding);
    }

    /// <summary>
    /// Requires the genuine completed owner without granting field-domain or source-read authority.
    /// </summary>
    internal void RequireCurrent(
        MySqlGraphMutationScope frame,
        GraphBinding binding
    )
    {
        RequireDeclarationCurrent(frame, binding);

        if (!_claimed || _uncertain)
        {
            throw Invalid("The installed observed operation has no genuine completed owner claim.");
        }
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
