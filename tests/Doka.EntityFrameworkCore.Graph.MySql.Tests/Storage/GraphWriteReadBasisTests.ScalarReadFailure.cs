namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriteReadBasisTests
{
    /// <summary>Fails native scalar execution after its owned row and cursor reservations exist.</summary>
    private sealed class ScalarReadFailure : DbCommandInterceptor
    {
        internal bool Armed { get; set; }
        internal Exception Failure { get; } = new InvalidOperationException("The scalar command failed.");
        internal int Attempts { get; private set; }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed && IsProtectedScalar(command))
            {
                Attempts++;

                throw Failure;
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Pauses only after native execution returned the real scalar reader to EF interception.</summary>
    private sealed class ScalarReaderBarrier : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal Task Reached => _reached.Task;
        internal DbDataReader? Reader { get; private set; }
        internal bool OrdinarySource { get; private set; }
        internal void Release() => _released.TrySetResult();

        /// <inheritdoc />
        public override async ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (eventData.CommandSource is CommandSource.LinqQuery
                && IsProtectedScalar(command))
            {
                Reader = result;
                OrdinarySource = true;
                _reached.TrySetResult();

                // WHY: The test releases this gate in finally even after canceling the operation.
                // Return the real reader so EF owns and closes it on the interrupted materialization path.
                await _released.Task;
            }

            return result;
        }
    }

    /// <summary>Declares a complete graph scope without public technical surrogates.</summary>
    public readonly record struct CurrentScopeKey(
        long Tenant,
        long Graph
    );

    /// <summary>Includes an immutable virtual kind before the actual native identifier.</summary>
    public readonly record struct CurrentNodeKey(
        byte Kind,
        Guid Id
    );

    /// <summary>Provides the typed facade for the actual local fixture graph.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CurrentGraph : GraphAccess<CurrentScopeKey, CurrentNodeKey>;

    /// <summary>Defines physical scope rows.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CurrentScope
    {
        /// <summary>Gets or sets the tenant coordinate.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the local graph coordinate.</summary>
        public long Graph { get; set; }
    }

    /// <summary>Keeps payload outside the native address index for actual clustered-lock oracles.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public class CurrentRow : INativeHostEntity
    {
        /// <summary>Records actual Host construction independently of scalar projection.</summary>
        public CurrentRow()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the tenant coordinate.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the local graph coordinate.</summary>
        public long Graph { get; set; }

        /// <summary>Gets or sets the physical locator within the scope.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets an explicitly selected unsigned 32-bit native locator.</summary>
        public uint UIntId { get; set; }

        /// <summary>Gets or sets an explicitly selected unsigned 64-bit native locator.</summary>
        public ulong ULongId { get; set; }

        /// <summary>Gets or sets the native identifier after the virtual kind coordinate.</summary>
        public Guid PublicId { get; set; }

        /// <summary>Gets or sets source participation.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets the ordinary global soft-delete filter value.</summary>
        public bool Deleted { get; set; }

        /// <summary>Gets or sets unindexed payload for current-row and lock oracles.</summary>
        public string? Payload { get; set; }
    }

    /// <summary>Supplies a real selected TPH leaf with another scalar payload.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CurrentLeaf : CurrentRow
    {
        /// <summary>Gets or sets another unindexed scalar belonging to the actual selected TPH leaf.</summary>
        public string? Note { get; set; }
    }

    /// <summary>Supplies an excluded sibling discriminator without a source predicate substitute.</summary>
    public sealed class CurrentSibling : CurrentRow;

    /// <summary>Maps actual endpoint roles without imposing graph interfaces on host rows.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CurrentEdge
    {
        /// <summary>Gets or sets the tenant coordinate.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the local graph coordinate.</summary>
        public long Graph { get; set; }

        /// <summary>Gets or sets the complete physical original locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the mapped source coordinate.</summary>
        public Guid From { get; set; }

        /// <summary>Gets or sets the mapped target coordinate.</summary>
        public Guid To { get; set; }
    }

    /// <summary>Provides an actual nontransactional table outside the configured graph source population.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class EngineProbe
    {
        /// <summary>Gets or sets the unrelated physical identity.</summary>
        public long Id { get; set; }
    }
}
