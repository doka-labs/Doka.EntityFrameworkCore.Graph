namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostOwnerAbsenceTests
{
    private static void ConfigurePrivate(
        ModelBuilder model,
        string mode
    )
    {
        ConfigureTables(model);
        model.HasGraph<PrivateAbsenceGraph>(graph =>
        {
            graph.IsDirected();

            if (mode is "fixed")
            {
                graph.FixedInstance(7L);
            }
            else
            {
                graph.Instances<Owner>(owner =>
                {
                    owner.HasGraphKey(row => row.Id);

                    if (mode is "mixed" or "mixed-global")
                    {
                        owner.HasVersion(row => row.Revision);
                    }

                    if (mode is "mixed-reverse" or "mixed-global-reverse")
                    {
                        owner.HasIncarnation(row => row.Incarnation);
                    }

                    if (mode is "mixed" or "mixed-reverse" or "private" or "private-split")
                    {
                        owner.PrivateProofs(proof =>
                        {
                            if (mode is "mixed-reverse" or "private" or "private-split")
                            {
                                proof.Version();
                            }

                            if (mode is "mixed" or "private")
                            {
                                proof.Incarnation();
                            }

                            proof.ToTable("AbsenceSourcePrivate");
                        });
                    }
                });
            }

            graph.HostNodes<Node>(node =>
            {
                node.HasNodeKey(row => row.Id);

                if (mode is not "fixed")
                {
                    node.HasGraphKey(row => row.GraphId);
                }
            });

            if (mode is "mixed-global" or "mixed-global-reverse" or "private-split" or "global" or "fixed")
            {
                graph.PrivateInstanceProofs(proof =>
                {
                    if (mode is "mixed-global-reverse" or "global" or "fixed")
                    {
                        proof.Version();
                    }

                    if (mode is "mixed-global" or "private-split" or "global" or "fixed")
                    {
                        proof.Incarnation();
                    }

                    proof.ToTable("AbsenceGlobalPrivate");
                });
            }

            graph.HasHostReadProof<long>(
                "missing-private",
                proof =>
                {
                    if (mode is "global" or "fixed")
                    {
                        proof.FromPrivateInstance();
                    }
                    else
                    {
                        proof.FromInstance<Owner>();
                    }

                    proof.HostNodes<Node>();
                });
        });
    }

    /// <summary>Keeps the real native owner query and returns only an untrusted managed reader view.</summary>
    private sealed class HiddenOwnerFault : DbCommandInterceptor
    {
        private readonly string _mode;

        public HiddenOwnerFault(
            string mode
        )
        {
            _mode = mode;
        }

        internal bool Armed { get; set; }
        internal HiddenOwnerReader? Reader { get; private set; }

        /// <inheritdoc />
        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            var prefix = _mode is "existence"
                ? "SELECT 1 FROM `AbsenceOwners`"
                : "SELECT `RowId`, `Revision`";

            if (Armed
                && Reader is null
                && command.CommandText.StartsWith(prefix, StringComparison.Ordinal))
            {
                Reader = new HiddenOwnerReader(result, _mode);

                return ValueTask.FromResult<DbDataReader>(Reader);
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Changes only independent cleanup ownership after the actual native catalog execution.</summary>
    private sealed class AbsenceCatalogFault : DbCommandInterceptor
    {
        private readonly Exception _cleanupFailure;
        private readonly Exception _managedFailure;
        private readonly CancellationTokenSource? _provided;

        public AbsenceCatalogFault(
            Exception managedFailure,
            Exception cleanupFailure,
            CancellationTokenSource? provided
        )
        {
            _managedFailure = managedFailure;
            _cleanupFailure = cleanupFailure;
            _provided = provided;
        }

        internal bool Armed { get; set; }
        internal AbsenceFaultReader? Reader { get; private set; }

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
                && command.CommandText.StartsWith("SELECT r.positionId, c.COLUMN_TYPE", StringComparison.Ordinal))
            {
                Reader = new AbsenceFaultReader(result, _managedFailure, _cleanupFailure);
                _provided?.Cancel();

                return ValueTask.FromResult<DbDataReader>(Reader);
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Supplies the selected private-owner composition without exposing storage assumptions.</summary>
    public sealed class PrivateAbsenceGraph : GraphAccess<long, long>;

    /// <summary>Checks a nullable mapped value independently of physical owner existence.</summary>
    public sealed class NullableAbsenceGraph : GraphAccess<long, long>;

    /// <summary>Names the complete composite canonical graph identity.</summary>
    /// <param name="Tenant">The literal-selected canonical tenant coordinate.</param>
    /// <param name="Id">The mapped native text graph coordinate.</param>
    public sealed record CompositeDomain(
        long Tenant,
        string Id
    );

    /// <summary>Uses a canonical coordinate tuple independently of native physical owner addresses.</summary>
    public sealed class CompositeAbsenceGraph : GraphAccess<CompositeDomain, long>;

    /// <summary>Uses an independent physical owner PK and one native text scope coordinate.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeOwner
    {
        /// <summary>Gets or sets the independent native owner locator.</summary>
        public long RowId { get; set; }

        /// <summary>Gets or sets the mapped canonical text scope.</summary>
        public string GraphId { get; set; } = string.Empty;

        /// <summary>Gets or sets the Host-owned version.</summary>
        public long Version { get; set; }

        /// <summary>Gets or sets the Host-owned incarnation.</summary>
        public long Incarnation { get; set; }
    }

    /// <summary>Supplies the full canonical scope independently of the owner's literal coordinate.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeNode
    {
        /// <summary>Gets or sets the native and canonical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the complete canonical tenant coordinate.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the native text graph coordinate.</summary>
        public string GraphId { get; set; } = string.Empty;
    }

    /// <summary>Provides the actual typed definition without making the Host owner inherit GraphAccess.</summary>
    public sealed class AbsenceGraph : GraphAccess<long, long>;

    /// <summary>Separates the physical PK from the complete canonical graph identity.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Owner
    {
        /// <summary>Gets or sets the independent physical locator.</summary>
        public long RowId { get; set; }

        /// <summary>Gets or sets the canonical graph identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the Host-owned version, including the valid scalar zero.</summary>
        public long Revision { get; set; }

        /// <summary>Gets or sets a nullable Host component independently of physical row presence.</summary>
        public long? NullableRevision { get; set; }

        /// <summary>Gets or sets the independently selected lifetime component.</summary>
        public long Incarnation { get; set; }
    }

    /// <summary>Supplies an ordinary explicitly covered structural source for the owner declaration.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Node
    {
        /// <summary>Gets or sets the physical and canonical node identifier.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the complete graph scope.</summary>
        public long GraphId { get; set; }
    }
}
