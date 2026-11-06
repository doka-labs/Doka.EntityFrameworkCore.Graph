namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Borrows either an actual created temporary table or an actual completed installed operation.</summary>
internal sealed class MySqlGraphObservedTable : IDisposable
{
    private readonly GraphBinding _binding;
    private readonly MySqlGraphMutationScope _frame;
    private readonly MySqlGraphInstalledObservedClaim? _installed;
    private readonly MySqlGraphTemporaryWorkspace.Table? _temporary;
    private bool _disposed;

    private MySqlGraphObservedTable(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        MySqlGraphTemporaryWorkspace.Table? temporary,
        MySqlGraphInstalledObservedClaim? installed
    )
    {
        _frame = frame;
        _binding = binding;
        _temporary = temporary;
        _installed = installed;
    }

    internal string Address => _temporary?.Address
        ?? _installed?.Address
        ?? throw Invalid("The observed table has no genuine native storage owner.");

    /// <summary>Revokes only this borrowed wrapper; its real workspace or installed claim owns cleanup.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _frame.Execution.Release(1);
    }

    internal static MySqlGraphObservedTable FromTemporary(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        MySqlGraphTemporaryWorkspace.Table table
    )
    {
        table.RequireCurrent(frame, binding);
        frame.Execution.Retain(1);

        try
        {
            return new MySqlGraphObservedTable(frame, binding, table, null);
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(MySqlGraphMutationCleanup.Release(frame.Boundary, frame.Execution, 1, primary));

            throw;
        }
    }

    internal static MySqlGraphObservedTable FromInstalled(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        MySqlGraphInstalledObservedClaim claim
    )
    {
        claim.RequireCurrent(frame, binding);
        frame.Execution.Retain(1);

        try
        {
            return new MySqlGraphObservedTable(frame, binding, null, claim);
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(MySqlGraphMutationCleanup.Release(frame.Boundary, frame.Execution, 1, primary));

            throw;
        }
    }

    /// <summary>Requires the exact original frame, captured binding and real native owner.</summary>
    internal void RequireCurrent(
        MySqlGraphMutationScope frame,
        GraphBinding binding
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!ReferenceEquals(frame, _frame)
            || !ReferenceEquals(binding, _binding))
        {
            throw Invalid("The observed table belongs to another actual frame or captured binding.");
        }

        if (_temporary is { } temporary)
        {
            temporary.RequireCurrent(frame, binding);
        }
        else
        {
            (_installed ?? throw Invalid("The observed table has no actual owner."))
                .RequireCurrent(frame, binding);
        }
    }

    /// <summary>Gets the genuine temporary variant without turning installed metadata into a temp capability.</summary>
    internal MySqlGraphTemporaryWorkspace.Table RequireTemporary(
        MySqlGraphMutationScope frame,
        GraphBinding binding
    )
    {
        RequireCurrent(frame, binding);

        return _temporary ?? throw Invalid("The observed table is an installed operation, not a temporary CREATE.");
    }

    /// <summary>Gets the genuine completed installed claim without an address-only or model-only fallback.</summary>
    internal MySqlGraphInstalledObservedClaim RequireInstalled(
        MySqlGraphMutationScope frame,
        GraphBinding binding
    )
    {
        RequireCurrent(frame, binding);

        return _installed ?? throw Invalid("The observed table is temporary and has no installed operation claim.");
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) =>
        new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
