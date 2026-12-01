namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Shares the concrete typed row protocol between the two native workspace lifetimes.</summary>
internal abstract partial class MySqlGraphWorkset<TNodeKey> : GraphWorkset<TNodeKey>
    where TNodeKey : notnull
{
    // WHY: Immutable constant data; each closed generic type holding its own copy shares no state.
    // ReSharper disable once StaticMemberInGenericType
    private static readonly string[] s_prefixColumns = ["OperationId", "Sequence"];

    private static readonly ConditionalWeakTable<GraphKeyDescriptor, Lazy<Func<object?[], TNodeKey>>> s_composers =
        new();

    private readonly Func<object?[], TNodeKey> _compose;
    private readonly GraphKeyDescriptor? _graphKey;
    private readonly object?[] _graphParts;
    private readonly IEntityType _row;
    private long _continuation;
    private long _currentCount;
    private bool _currentExhausted;
    private bool _disposed;
    private bool _failed;
    private long _nextCount;
    private long _pendingUnits;
    private bool _portionActive;
    private long _roundEnd;
    private long _sequence;
    private long _visitedCount;

    protected MySqlGraphWorkset(
        MySqlGraphSession session,
        GraphInstanceKey graphKey,
        Guid operationId,
        string visited,
        string current,
        string next,
        GraphWorksetIdentityLayout layout,
        bool discoveryRounds = false
    )
    {
        MySqlGraphWorksetModelPolicy.Validate(session);
        Session = session;
        Storage = MySqlGraphWorksetContext.ForQuery(session);
        OperationId = operationId;
        Layout = layout;
        DiscoveryRounds = discoveryRounds;
        VisitedTable = visited;
        CurrentTable = discoveryRounds
            ? visited
            : current;

        NextTable = discoveryRounds
            ? visited
            : next;

        Key = MySqlGraphWorksetModelPolicy.NodeKey(session.Descriptor);
        _graphKey = MySqlGraphWorksetModelPolicy.GraphKey(session.Descriptor);
        _row = session.Descriptor.Workset.Model.FindEntityType(session.Descriptor.Workset.NodeEntityName)!;
        session.Execution.Retain(1);

        try
        {
            _graphParts = _graphKey is null
                ? []
                : graphKey.Split(_graphKey);

            _compose = s_composers.GetValue(
                    Key,
                    static key =>
                        new Lazy<Func<object?[], TNodeKey>>(
                            () => CreateComposer(key),
                            LazyThreadSafetyMode.ExecutionAndPublication))
                .Value;
        }
        catch
        {
            session.Execution.Release(1);

            throw;
        }
    }

    internal MySqlGraphSession Session { get; }
    protected MySqlGraphWorksetContext Storage { get; }
    internal Guid OperationId { get; }
    internal GraphKeyDescriptor Key { get; }
    internal string VisitedTable { get; }
    internal string CurrentTable { get; private set; }
    internal string NextTable { get; private set; }
    internal bool RequiresHostAbort { get; private set; }
    internal bool RequiresSessionDiscard { get; private set; }
    protected abstract bool Temporary { get; }

    /// <summary>Retains physical identity independently of the complete stored scope and node values.</summary>
    protected GraphWorksetIdentityLayout Layout { get; }

    /// <summary>Gets whether complete native node identity keys admit candidates without rowwise proofs.</summary>
    protected bool IdentityKeyed => Layout.IdentityKeyed;

    /// <summary>Gets whether frontier roles alias one native canonical identity relation.</summary>
    private bool DiscoveryRounds { get; }
}
