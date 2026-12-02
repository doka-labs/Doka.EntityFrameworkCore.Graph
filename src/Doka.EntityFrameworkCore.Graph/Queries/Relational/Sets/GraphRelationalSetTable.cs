namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns finite database result/frontier rows in one qualified native session.</summary>
/// <remarks>All de-duplication and exclusion use the copied native coordinate domains.</remarks>
internal sealed partial class GraphRelationalSetTable : GraphRelationalSetStorage
{
    private static readonly string[] s_resultColumns = ["Direct", "Kind", "EffectOperation", "EffectKind"];
    private static readonly string[] s_installedPrefixColumns = ["OperationId", "Sequence"];
    private static readonly string[] s_temporaryPrefixColumns = ["Sequence"];

    private readonly GraphBinding _binding;
    private readonly GraphRelationalWorkspaceDialect _dialect;
    private readonly GraphExecutionScope _execution;

    private readonly GraphKeyDescriptor? _graphKey;

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private readonly object?[] _graphParts;
    private readonly HashSet<Expression> _knownRoots = new(ReferenceEqualityComparer.Instance);
    private readonly Guid _operation = Guid.NewGuid();
    private readonly string _parameterPrefix;
    private readonly Dictionary<string, Role> _roles = new(StringComparer.Ordinal);
    private readonly GraphRelationalReadSession _session;
    private readonly ISqlGenerationHelper _sql;
    private bool _disposed;
    private bool _ownerClaimed;
    private bool _ownerUncertain;
    private bool _published;
    private long _retained;

    internal GraphRelationalSetTable(
        GraphBinding binding,
        GraphInstanceKey graph,
        GraphRelationalReadSession session,
        GraphExecutionScope execution,
        GraphRelationalWorkspaceDialect dialect
    )
    {
        _binding = binding;
        _session = session;
        _execution = execution;
        _dialect = dialect;
        _parameterPrefix = "r" + _operation.ToString("N") + "_";
        _sql = session.Context.GetService<ISqlGenerationHelper>();
        Metadata = binding.Descriptor.Workset.RequireResult(binding.Descriptor);
        _graphKey = binding.Descriptor.Sources.FirstOrDefault(source => source.GraphKey is not null)
            ?.GraphKey;

        _graphParts = _graphKey is null
            ? []
            : GraphRelationalProjection.Split(_graphKey, graph);

        execution.Retain(1);
    }

    internal override IEntityType Metadata { get; }
    internal override IReadOnlySet<Expression> KnownRoots => _knownRoots;

    private bool Installed => _binding.Descriptor.Workset.IsInstalled;
    internal override void Publish() => _published = true;

    /// <summary>Claims a fresh finite role before publishing any query root that can consume it.</summary>
    internal override ValueTask<string> CreateAsync(
        CancellationToken cancellationToken
    ) => CreateCoreAsync([], cancellationToken);

    /// <summary>Claims a fresh role whose temporary table already declares the given inline lookup indexes.</summary>

    // WHY: CreateAsync returns this ValueTask<string> unchanged as its override contract, and CreateLookupAsync awaits
    // it inside the same ValueTask<string> contract.
    private async ValueTask<string> CreateCoreAsync(
        IReadOnlyList<string> inlineIndexes,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _session.Validate(_execution, cancellationToken);
        string address;

        if (Installed)
        {
            await ClaimOwnerAsync(cancellationToken)
                .ConfigureAwait(false);

            var entity = InstalledRole();
            await _session
                .RequireReadViewAsync([entity], cancellationToken)
                .ConfigureAwait(false);

            foreach (var property in Metadata.GetProperties())
            {
                if (Coordinate(property.Name) is { } component)
                {
                    await _session
                        .QualifyWorkspaceCoordinateAsync(
                            _binding.Descriptor,
                            component,
                            cancellationToken,
                            entity.FindProperty(property.Name)!)
                        .ConfigureAwait(false);
                }
            }

            await _dialect
                .RequireLookupIndexesAsync(_session, entity, cancellationToken)
                .ConfigureAwait(false);

            address = _sql.DelimitIdentifier(entity.GetTableName()!, entity.GetSchema());
        }
        else
        {
            List<string> fields = [];

            foreach (var property in Metadata.GetProperties())
            {
                var native = Coordinate(property.Name) is { } component
                    ? await _session
                        .QualifyWorkspaceCoordinateAsync(
                            _binding.Descriptor,
                            component,
                            cancellationToken,
                            property)
                        .ConfigureAwait(false)
                    : null;

                fields.Add(FieldSql(property, native));
            }

            address = Quote(
                _dialect.TemporaryName(
                    "dg_"
                    + Guid
                        .NewGuid()
                        .ToString("N")));

            await ExecuteAsync(
                    _dialect.CreateTemporaryTableSql(address, string.Join(", ", fields.Concat(inlineIndexes))),
                    [],
                    _ =>
                    {
                        _roles.Add(
                            address,
                            new Role
                            {
                                Creation = GraphRelationalTemporaryCreation.Capture(_session),
                            });
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (Installed)
        {
            _roles.Add(address, new Role());
        }

        return address;
    }

    private sealed class Role
    {
        internal long Count;
        internal GraphRelationalTemporaryCreation Creation;
        internal long Sequence;
        internal List<string> UnindexedLookups { get; } = [];
    }

    private sealed class RootReceipts : ExpressionVisitor
    {
        private readonly HashSet<Expression> _receipts;

        public RootReceipts(
            HashSet<Expression> receipts
        )
        {
            _receipts = receipts;
        }

        protected override Expression VisitExtension(
            Expression node
        )
        {
            if (node is EntityQueryRootExpression)
            {
                _receipts.Add(node);

                return node;
            }

            return base.VisitExtension(node);
        }
    }
}
