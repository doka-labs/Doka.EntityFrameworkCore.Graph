namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns one save pass's exact binding, child borrow and provisional output storage.</summary>
internal sealed class GraphHostProofSaveAttempt : IDisposable
{
    private readonly GraphHostProofSaveOwner _owner;
    private IUpdateAdapter? _adapter;
    private bool _borrowed;
    private bool _disposed;
    private IList<IUpdateEntry>? _entries;
    private bool _executed;

    private bool _observedBatch;

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private object?[]? _outputs;
    private ExceptionDispatchInfo? _primary;
    private long _reserved;

    /// <summary>Binds a real native producer to one immutable plan and the existing execution budgets.</summary>
    internal GraphHostProofSaveAttempt(
        GraphHostProofSavePlan plan,
        GraphHostProofSaveOwner owner,
        GraphExecutionScope execution
    )
    {
        ArgumentNullException.ThrowIfNull(owner);
        Plan = plan;
        _owner = owner;
        Execution = execution;
        plan.Rental.Validate();
    }

    /// <summary>Gets the closed admitted preflight envelope.</summary>
    internal GraphHostProofSavePlan Plan { get; }

    /// <summary>Gets the same execution that accounts for provisional output storage.</summary>
    internal GraphExecutionScope Execution { get; }

    /// <summary>Gets the first originating failure without replacing its object, type, stack or token.</summary>
    internal Exception? PrimaryFailure => _primary?.SourceException;

    /// <summary>Gets whether the actual capture stage completed, including a successful empty output set.</summary>
    /// <remarks>This execution fact grants no permission and does not prove persisted effects.</remarks>
    internal bool HasCapturedOutputs => _outputs is not null;

    /// <summary>Gets whether actual EF preparation exposed a batch or entered the original executor.</summary>
    /// <remarks>This observation does not prove that any command or persisted effect completed.</remarks>
    internal bool HasObservedBatch => _observedBatch || _executed;

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Gets provisional outputs only after the complete capture succeeds and before disposal.</summary>
    internal IReadOnlyList<object?> CapturedOutputs => _outputs
        ?? throw new InvalidOperationException("Outputs have not been captured successfully.");

    /// <summary>Releases only this attempt's references/storage and child, never the Host transaction.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _entries = null;
        _adapter = null;
        ReleaseOutputs();
        EndExecution();
    }

    /// <summary>Binds EF's actual write list and adapter once; no discovery substitute may replace either.</summary>
    internal void BindWriteSet(
        IList<IUpdateEntry> entries,
        IUpdateAdapter adapter
    )
    {
        Validate();

        if (_entries is not null
            && (!ReferenceEquals(_entries, entries) || !ReferenceEquals(_adapter, adapter)))
        {
            throw GraphHostProofSavePlan.Invalid("A save attempt cannot bind a different actual EF list or adapter.");
        }

        _entries = entries;
        _adapter = adapter;
        CheckEntries(entries);
    }

    /// <summary>Rechecks the same actual list, from the given entry on, after lazy native preparation may have
    /// expanded it.</summary>
    internal void CheckEntries(
        IList<IUpdateEntry> entries,
        int first = 0
    )
    {
        Validate();

        if (!ReferenceEquals(_entries, entries))
        {
            throw GraphHostProofSavePlan.Invalid("Preparation changed the actual bound write list.");
        }

        // WHY: Keep ordered index access to validate actual EF entries in their existing command order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = first; index < entries.Count; index++)
        {
            Plan.CheckEntry(entries[index]);
        }
    }

    /// <summary>Checks real batch entry identities without forcing lazy column-modification construction.</summary>
    internal void CheckBatch(
        ModificationCommandBatch batch
    )
    {
        Validate();
        RequireBound();
        _observedBatch = true;

        // WHY: Entries are public preparation facts. ColumnModifications can build lazy SQL state.
        // WHY: Keep ordered index access to validate actual EF commands and entries in their existing order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var command = 0; command < batch.ModificationCommands.Count; command++)
        {
            var entries = batch.ModificationCommands[command].Entries;

            // WHY: Keep ordered index access to validate actual EF commands and entries in their existing order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < entries.Count; index++)
            {
                Plan.CheckEntry(entries[index]);
            }
        }
    }

    /// <summary>Rejects alternate preparation or execution before EF has bound its actual list and adapter.</summary>
    internal void RequireBound()
    {
        if (_entries is null
            || _adapter is null)
        {
            throw GraphHostProofSavePlan.Invalid("An actual EF write list and adapter must be bound first.");
        }
    }

    /// <summary>Validates and lends one real native child immediately before the original executor is called.</summary>
    internal void BeforeExecute(
        IRelationalConnection connection
    )
    {
        Validate();
        RequireBound();

        if (_executed)
        {
            throw GraphHostProofSavePlan.Invalid("A prepared save pass cannot execute or replay twice.");
        }

        _owner.ValidateFrame(Plan.Rental, Execution, connection);
        _owner.BeginEfChild();
        _borrowed = true;
        _executed = true;
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Reserves, resolves and snapshots all declared outputs atomically before relational reset.</summary>
    internal void CaptureOutputs()
    {
        Validate();

        if (!_executed
            || _outputs is not null)
        {
            throw GraphHostProofSavePlan.Invalid("Output capture requires one successful admitted execution.");
        }

        var count = Plan.Outputs.Count;
        Execution.Retain((long)count + 1);
        _reserved = (long)count + 1;
        object?[]? values = null;

        try
        {
            values = new object?[count];

            for (var index = 0; index < count; index++)
            {
                Execution.Checkpoint();
                var slot = Plan.Outputs[index];
                var property = slot.Selection.Metadata;
                var value = slot.Entry.GetCurrentValue(property);

                if (slot.Entry.HasTemporaryValue(property)
                    || slot.Entry.IsConceptualNull(property)
                    || (value is null && !property.IsNullable)
                    || (slot.Entry.IsStoreGenerated(property)
                        && !slot.Entry.HasStoreGeneratedValue(property)
                        && !slot.Entry.HasExplicitValue(property)
                        && !slot.InitialValue.IsSpecified))
                {
                    throw GraphHostProofSavePlan.Invalid("A required generated output is still unresolved.");
                }

                if (slot is { Principal: { } principal, PrincipalProperty: { } principalProperty }
                    && (principal.HasTemporaryValue(principalProperty)
                        || principal.IsConceptualNull(principalProperty)
                        || !property
                            .GetKeyValueComparer()
                            .Equals(value, principal.GetCurrentValue(principalProperty))))
                {
                    throw GraphHostProofSavePlan.Invalid("An output differs from its actual resolved EF principal.");
                }

                values[index] = GraphHostProofValueSnapshots.Snapshot(slot.Selection.SnapshotComparer, value);
            }

            Execution.Checkpoint();
            _outputs = values;
        }
        catch
        {
            if (values is not null)
            {
                Array.Clear(values);
            }

            ReleaseOutputs();

            throw;
        }
    }

    /// <summary>Retains and forwards only the first originating exception.</summary>
    internal void RecordPrimary(
        Exception primary
    )
    {
        if (_primary is null)
        {
            _primary = ExceptionDispatchInfo.Capture(primary);
            _owner.RecordPrimary(primary);
        }
    }

    /// <summary>Forwards independent cleanup without creating another failure ledger.</summary>
    internal void RecordCleanup(
        Exception cleanup
    ) => _owner.RecordCleanup(cleanup);

    /// <summary>Rethrows the retained original exception with its original dispatch information.</summary>
    internal void RethrowPrimary() => _primary?.Throw();

    /// <summary>Revokes a borrowed child once, clearing ownership before invoking native cleanup.</summary>
    internal void EndExecution()
    {
        if (_borrowed)
        {
            _borrowed = false;
            _owner.EndEfChild();
        }
    }

    /// <summary>Checks disposal, actual rental and the same execution's cancellation/time limits.</summary>
    internal void Validate()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Plan.Rental.Validate();
        Execution.Checkpoint();
    }

    private void ReleaseOutputs()
    {
        if (_outputs is { } values)
        {
            Array.Clear(values);
            _outputs = null;
        }

        if (_reserved != 0)
        {
            Execution.Release(_reserved);
            _reserved = 0;
        }
    }
}
