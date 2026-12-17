namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Owns finite native result tuples under temporary or explicitly installed operation storage.</summary>
internal sealed partial class MySqlGraphSetTable : GraphRelationalSetStorage
{
    private static readonly string[] s_ownerColumns = ["OperationId"];
    private static readonly string[] s_completeColumns = ["Direct", "Kind", "EffectOperation", "EffectKind"];
    private static readonly string[] s_installedPrefixColumns = ["OperationId", "Sequence"];
    private static readonly string[] s_transientPrefixColumns = ["Sequence"];

    private static readonly ConditionalWeakTable<GraphExecutionScope, ProducerSlots> s_producers = new();
    private readonly MySqlGraphWorksetContext _context;

    private readonly GraphKeyDescriptor? _graphKey;

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private readonly object?[] _graphParts;
    private readonly bool _installed;
    private readonly HashSet<Expression> _knownRoots = new(ReferenceEqualityComparer.Instance);
    private readonly Guid _operation = Guid.NewGuid();
    private readonly string _parameterPrefix;
    private readonly string _producerRole;
    private readonly Dictionary<string, Role> _roles = new(StringComparer.Ordinal);
    private readonly MySqlGraphTemporaryWorkspace _workspace;
    private bool _disposed;
    private string? _ownerAddress;
    private bool _ownerClaimed;
    private bool _ownerReserved;
    private bool _ownerUncertain;
    private bool _published;
    private long _retained;

    internal MySqlGraphSetTable(
        MySqlGraphSession session,
        GraphInstanceKey graphKey
    )
    {
        Session = session;
        _context = MySqlGraphWorksetContext.ForQuery(session);
        _workspace = new MySqlGraphTemporaryWorkspace(_context);
        Metadata = session.Descriptor.Workset.RequireResult(session.Descriptor);
        _graphKey = MySqlGraphWorksetModelPolicy.GraphKey(session.Descriptor);
        _graphParts = _graphKey is null
            ? []
            : graphKey.Split(_graphKey);

        _installed = session.Descriptor.Workset.IsInstalled;

        // WHY: A restricted account of the same execution shares its connection and therefore its temporary tables,
        // so every account of one execution claims from the slots of its root.
        _producerRole = "r"
            + s_producers
                .GetValue(session.Execution.Root, static _ => new ProducerSlots())
                .Claim()
                .ToString(CultureInfo.InvariantCulture);

        _parameterPrefix = _producerRole + "_";
        session.Execution.Retain(1);
    }

    /// <summary>Marks captured facts that must survive a mutation of the original rows.</summary>
    internal bool CapturingForWrite { get; set; }

    internal override IReadOnlySet<Expression> KnownRoots => _knownRoots;
    internal override IEntityType Metadata { get; }

    private MySqlGraphSession Session { get; }

    internal override void Publish() => _published = true;

    internal override ValueTask<string> CreateAsync(
        CancellationToken cancellationToken
    ) => CreateLookupAsync([], cancellationToken);

    private sealed class RootReceipts : ExpressionVisitor
    {
        private readonly HashSet<Expression> _roots;

        public RootReceipts(
            HashSet<Expression> roots
        )
        {
            _roots = roots;
        }

        protected override Expression VisitExtension(
            Expression node
        )
        {
            if (node is EntityQueryRootExpression)
            {
                _roots.Add(node);

                return node;
            }

            return base.VisitExtension(node);
        }
    }

    private sealed class Role
    {
        internal string? CurrentPairs { get; set; }
        internal string? ComparisonPairs { get; init; }
        internal string? PairProjection { get; init; }
        internal bool HasPairLookup { get; init; }
        internal bool HasForwardPrefix { get; init; }
        internal bool HasReversePrefix { get; init; }
        internal long Sequence { get; set; }
        internal long Count { get; set; }
    }

    /// <summary>Keeps simultaneous producers distinct while repeated execution shapes reuse native SQL.</summary>
    private sealed class ProducerSlots
    {
        private readonly Lock _gate = new();
        private int _next;

        internal int Claim()
        {
            lock (_gate)
            {
                var slot = _next;
                _next = checked(slot + 1);

                return slot;
            }
        }
    }
}
