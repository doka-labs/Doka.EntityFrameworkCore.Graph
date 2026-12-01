namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostDomainProtectionTests
{
    /// <summary>Faults one real selected reader after native execution while retaining its native disposal.</summary>
    private sealed class CatalogReaderFault
        : DbCommandInterceptor
    {
        private readonly CancellationTokenSource? _cancelAfterNativeRead;
        private readonly Exception _cleanupFailure;
        private readonly Exception _readFailure;

        public CatalogReaderFault(
            Exception readFailure,
            Exception cleanupFailure,
            string prefix = "SELECT r.positionId, c.COLUMN_TYPE",
            CancellationTokenSource? cancelAfterNativeRead = null
        )
        {
            _readFailure = readFailure;
            _cleanupFailure = cleanupFailure;
            _cancelAfterNativeRead = cancelAfterNativeRead;
            Prefix = prefix;
        }

        internal bool Armed { get; set; }
        internal string Prefix { get; set; }
        internal NativeFaultReader? Reader { get; private set; }

        /// <inheritdoc />
        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed
                && Reader is null
                && command.CommandText.StartsWith(Prefix, StringComparison.Ordinal))
            {
                Reader = new NativeFaultReader(result, _readFailure, _cleanupFailure);

                // WHY: Cancellation is real and belongs to the supplied request token after
                // actual native execution. The managed reader remains only the EF cleanup owner.
                _cancelAfterNativeRead?.Cancel();

                return ValueTask.FromResult<DbDataReader>(Reader);
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Names the actual composite domain definition.</summary>
    public sealed class CompositeGraph : GraphAccess<Domain, long>;

    /// <summary>Names selected existing private component ownership without supplying initialization.</summary>
    public sealed class PrivateHostGraph : GraphAccess<long, long>;

    /// <summary>Preserves both independent canonical coordinates.</summary>
    /// <param name="Tenant">The tenant coordinate.</param>
    /// <param name="Id">The instance coordinate within the tenant.</param>
    public readonly record struct Domain(
        long Tenant,
        long Id
    );

    /// <summary>Owns a real composite domain and its existing Host proof components.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeOwner
    {
        /// <summary>Gets or sets the first actual domain coordinate.</summary>
        public long TenantId { get; set; }

        /// <summary>Gets or sets the second actual domain coordinate.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the existing Host revision.</summary>
        public long Revision { get; set; }

        /// <summary>Gets or sets the existing Host lifetime.</summary>
        public Guid Incarnation { get; set; }
    }

    /// <summary>Keeps physical identity separate from composite graph membership.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeNode
    {
        /// <summary>Gets or sets the complete physical locator.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the first domain coordinate.</summary>
        public long TenantId { get; set; }

        /// <summary>Gets or sets the second domain coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the existing local participation predicate.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Exposes a complete composite dependency domain independently of its own locator.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeBarrier
    {
        /// <summary>Gets or sets the complete physical locator.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the first domain coordinate.</summary>
        public long TenantId { get; set; }

        /// <summary>Gets or sets the second domain coordinate.</summary>
        public long GraphId { get; set; }
    }

    /// <summary>Names the first actual finite Host domain definition.</summary>
    public sealed class HostGraph : GraphAccess<long, long>;

    /// <summary>Names an independent definition sharing this Host context and proof-owner table.</summary>
    public sealed class OtherHostGraph : GraphAccess<long, long>;

    /// <summary>Stores existing mapped Host version and lifetime components.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Owner
    {
        /// <summary>Gets or sets the complete graph domain.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the existing Host revision.</summary>
        public long Revision { get; set; }

        /// <summary>Gets or sets the existing Host lifetime identity.</summary>
        public Guid Incarnation { get; set; }
    }

    /// <summary>Exposes participation controlled by an actual related Rule root.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Node
    {
        /// <summary>Gets or sets the complete physical locator.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the domain projection.</summary>
        public long DomainId { get; set; }

        /// <summary>Gets or sets the actual navigation used by the existing source predicate.</summary>
        public List<Rule> Rules { get; set; } = [];
    }

    /// <summary>Represents declared writers affecting actual node participation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Rule
    {
        /// <summary>Gets or sets the complete physical locator.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the old/current domain projection.</summary>
        public long DomainId { get; set; }

        /// <summary>Gets or sets the existing host node relationship.</summary>
        public long NodeId { get; set; }

        /// <summary>Gets or sets the existing participation value.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Isolates native dependency gap locks from FK parent-row locking.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Barrier
    {
        /// <summary>Gets or sets the complete physical locator.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the complete domain projection.</summary>
        public long DomainId { get; set; }
    }
}
