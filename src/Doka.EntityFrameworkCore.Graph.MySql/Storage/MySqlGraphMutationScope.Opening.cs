namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphMutationScope
{
    /// <summary>Captures the actual Host frame without creating a marker before native participation.</summary>
    /// <remarks>The caller creates the facts before opening, so even acquisition failure has an outer owner.</remarks>
    internal static async ValueTask<MySqlGraphMutationScope> OpenAsync(
        GraphBinding binding,
        GraphExecutionScope execution,
        MySqlGraphMutationBoundary facts,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(facts);
        facts.Claim();
        MySqlGraphMutationScope? scope = null;

        try
        {
            var transaction = RequireHostTransaction(binding, execution, cancellationToken);
            var lease = await MySqlGraphSessionLease
                .OpenAsync(binding.Rental, execution, transaction, facts, cancellationToken)
                .ConfigureAwait(false);

            facts.LeaseAcquired = true;
            scope = new MySqlGraphMutationScope(binding, lease, execution, facts);
            lease.BindMutationBoundary(facts);
            scope.EnterNativeFrame();

            var combine = SharesEntryProbe(lease, binding);
            MySqlGraphRuntimeFacts? runtimeFacts = null;
            var entry = await MySqlGraphRuntimeFacts
                .ReadTransactionStateAsync(
                    lease,
                    execution,
                    cancellationToken,
                    combine
                        ? value => runtimeFacts = value
                        : null)
                .ConfigureAwait(false);

            scope.AcceptEntryState(lease, facts, entry, runtimeFacts);

            if (binding.Descriptor.Adjacency is not null)
            {
                var runtime = await scope
                    .GetRuntimeFactsAsync(cancellationToken)
                    .ConfigureAwait(false);

                await runtime
                    .RequireCompleteCascadesAsync(lease, execution, binding.Descriptor.Adjacency, cancellationToken)
                    .ConfigureAwait(false);
            }

            scope.Validate(cancellationToken);

            return scope;
        }
        catch (Exception primary)
        {
            facts.RecordPrimary(primary);

            if (scope is not null)
            {
                // WHY: The canceled forward token cannot prevent compensation of an acquired marker.
                await scope
                    .CompensateAsync(primary, CancellationToken.None)
                    .ConfigureAwait(false);

                await scope
                    .DisposeAsync()
                    .ConfigureAwait(false);
            }

            throw;
        }
    }

    private static IDbContextTransaction RequireHostTransaction(
        GraphBinding binding,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        binding.Validate();
        execution.Checkpoint(cancellationToken);
        binding.ValidateReferenceAddress();

        return binding.Context.GetService<IRelationalConnection>()
                .CurrentTransaction
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.IncompatibleReadView,
                "A graph mutation requires an existing host transaction.");
    }

    // WHY: Only stable server facts share the entry probe. Check transaction activity
    // and the current database again before locks and at the final boundary.
    private static bool SharesEntryProbe(
        MySqlGraphSessionLease lease,
        GraphBinding binding
    ) => lease.NativeConnection.ServerVersion.Contains("MariaDB", StringComparison.OrdinalIgnoreCase)
        && (binding.Context.Model.FindAnnotation(MySqlGraphJournalDefinition.AnnotationName) is not null
            || MySqlGraphJournalDefinition.Find(binding.Context) is not null
            || MySqlGraphJournalDefinition.Supports(binding.Descriptor));

    /// <summary>Records the entry probe and requires an active native host transaction.</summary>
    private void AcceptEntryState(
        MySqlGraphSessionLease lease,
        MySqlGraphMutationBoundary facts,
        (bool Active, string? Database) entry,
        MySqlGraphRuntimeFacts? runtimeFacts
    )
    {
        _runtimeFacts = runtimeFacts;
        facts.EntryTransactionActive = entry.Active;
        lease.HostProofAuthority?.ObserveActivity(entry.Active);
        ValidateAddress(entry.Database);

        if (facts.EntryTransactionActive is not true)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.IncompatibleReadView,
                "The required native host transaction is not active at mutation entry.");
        }

        var current = CurrentTransaction();
        facts.SupportsSavepoints = current.SupportsSavepoints;
    }

    private void EnterNativeFrame()
    {
        var authority = Lease.HostProofAuthority;

        if (authority is { IsRetired: false }
            && Lease.NativeTransaction is { } nativeTransaction
            && authority.Matches(Lease.NativeConnection, nativeTransaction))
        {
            NativeFrame = authority.EnterFrame(this);
        }
        else
        {
            // WHY: An unrelated old proof epoch cannot prohibit an ordinary graph frame in a
            // new Host transaction. Actual proof preparation separately requires a current epoch.
            authority?.Retire();
        }
    }
}
