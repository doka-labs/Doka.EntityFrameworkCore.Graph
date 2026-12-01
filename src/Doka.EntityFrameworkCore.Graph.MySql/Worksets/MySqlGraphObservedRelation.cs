namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Owns one complete observed canonical population on the original operation's native workspace.</summary>
internal sealed partial class MySqlGraphObservedRelation : IAsyncDisposable
{
    private static readonly ConditionalWeakTable<Expression, QueryRoot> s_queryRoots = new();
    private readonly long _metadataRecords;
    private readonly MySqlGraphWriteProtection.MaintenanceScope _scope;
    private long _count;
    private bool _disposed;
    private MySqlGraphNativeColumnFacts.StageDomains? _domains;
    private MySqlGraphInstalledObservedClaim? _installed;
    private CopyTarget? _pending;
    private bool _published;
    private long _reservedRows;
    private MySqlGraphNativeColumnFacts.ProtectedColumns? _sourceColumns;
    private MySqlGraphTemporaryWorkspace? _workspace;
    private bool _workspaceRecords;

    private MySqlGraphObservedRelation(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        MySqlGraphWriteProtection.CanonicalPrincipalRead purpose,
        GraphObservedRelationLayout layout,
        long metadataRecords
    )
    {
        _scope = scope;
        Purpose = purpose;
        Frame = scope.Protection.Frame;
        Binding = scope.Protection.Binding;
        Layout = layout;
        OperationId = Guid.NewGuid();
        _metadataRecords = metadataRecords;
    }

    internal GraphObservedRelationLayout Layout { get; }
    private Guid OperationId { get; }
    internal GraphBinding Binding { get; }

    internal MySqlGraphMutationScope Frame { get; }

    internal MySqlGraphWriteProtection.CanonicalPrincipalRead Purpose { get; }

    /// <summary>Borrows the exact source domains kept alive through stage cleanup.</summary>
    internal MySqlGraphNativeColumnFacts.ProtectedColumns SourceColumns
    {
        get
        {
            RequireCurrent(Frame, Binding.Descriptor);

            return _sourceColumns ?? throw Invalid("The empty observed population has no copied source fields.");
        }
    }

    /// <summary>Borrows the qualified native destination, independently of its observed row population.</summary>
    internal MySqlGraphNativeColumnFacts.StageDomains Domains
    {
        get
        {
            RequireCurrent(Frame, Binding.Descriptor);

            return _domains ?? throw Invalid("The empty observed population has no physical staging destination.");
        }
    }

    /// <summary>
    /// Counts distinct observed physical principals, retaining equal canonical tuples as separate rows.
    /// </summary>
    internal long Count
    {
        get
        {
            RequireCurrent(Frame, Binding.Descriptor);

            return _count;
        }
    }

    /// <summary>
    /// Exposes only the owned operation's carrier; execution must borrow an ObservedQueryInputs owner.
    /// </summary>
    internal IQueryable Query => CreateQuery(null, []);

    /// <summary>Quiesces owned scratch before releasing source domains and operation row reservations.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _published = false;
        Exception? failure = null;

        if (_workspace is { } workspace)
        {
            try
            {
                // WHY: Required scratch release cannot inherit forward cancellation;
                // individual native commands already honor the Host timeout.
                await workspace
                    .CleanupAsync(CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (Exception primary)
            {
                failure = primary;
            }
        }

        if (_installed is { } installed)
        {
            var cleanup = await GraphReadCleanup
                .CaptureAsync(installed, null)
                .ConfigureAwait(false);

            if (cleanup is not null)
            {
                failure = MySqlGraphMutationCleanup.Append(Frame.Boundary, failure, cleanup);
            }

            _installed = null;
        }

        failure = Release(_domains, failure);
        _domains = null;
        failure = Release(_sourceColumns, failure);
        _sourceColumns = null;
        _workspace = null;
        var retained = checked(_metadataRecords
            + _reservedRows
            + (_pending is null
                ? 0
                : 1)
            + (_workspaceRecords
                ? 2
                : 0));

        _pending = null;
        _reservedRows = 0;
        _count = 0;
        GraphReadCleanup.Throw(MySqlGraphMutationCleanup.Release(Frame.Boundary, Frame.Execution, retained, failure));
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
