namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Captures finite typed inputs before graph effects with bounded memory and private native storage.</summary>
internal sealed partial class GraphRelationalDbMutationInputStage : GraphRelationalMutationInputStage
{
    private const int MaximumBufferedRows = 128;
    private readonly GraphRelationalMutationBoundary _boundary;
    private readonly IReadOnlyList<GraphRelationalMutationInputColumn> _columns;
    private readonly List<GraphRelationalMutationInputRow> _direct = [];
    private readonly RelationalTypeMapping _integer;
    private readonly GraphRelationalSessionLease _lease;
    private readonly GraphRelationalMutationDialect _mutations;
    private readonly string _names;
    private readonly string _ordinal;
    private readonly Func<Expression, bool>? _ownsRoot;
    private readonly GraphRelationalReadSession _session;
    private readonly ISqlGenerationHelper _sql;
    private readonly string _table;
    private readonly GraphRelationalWorkspaceDialect _workspace;
    private long _count;
    private bool _created;
    private bool _createdInsideMarker;
    private bool _creationAttempted;
    private long _databaseRetained;
    private long _directRetained;
    private bool _disposed;
    private bool _reading;
    private bool _sealed;

    /// <summary>Describes a lazy owner so the mutation frame can register cleanup before any native dispatch.</summary>
    internal GraphRelationalDbMutationInputStage(
        GraphRelationalSessionLease lease,
        GraphRelationalReadSession session,
        GraphRelationalWorkspaceDialect workspace,
        GraphRelationalMutationDialect mutations,
        GraphRelationalMutationBoundary boundary,
        IReadOnlyList<GraphRelationalMutationInputColumn> columns,
        Func<Expression, bool>? ownsRoot = null
    )
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(mutations);
        ArgumentNullException.ThrowIfNull(boundary);
        ArgumentNullException.ThrowIfNull(columns);

        if (columns.Count == 0)
        {
            throw Invalid("A typed input stage requires at least one mapped scalar cell.");
        }

        _lease = lease;
        _session = session;
        _workspace = workspace;
        _mutations = mutations;
        _boundary = boundary;
        _ownsRoot = ownsRoot;
        _columns = columns;
        _sql = lease.Context.GetService<ISqlGenerationHelper>();
        _integer = lease
                .Context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(long))
            ?? throw Invalid("A native input stage requires an exact Int64 ordinal mapping.");

        _table = _sql.DelimitIdentifier(
            workspace.TemporaryName(
                "dg_input_"
                + Guid
                    .NewGuid()
                    .ToString("N")));

        _ordinal = _sql.DelimitIdentifier("ordinal");
        _names = string.Join(", ", columns.Select(column => _sql.DelimitIdentifier(column.Name)));
    }

    private GraphExecutionScope Execution => _lease.Execution;

    /// <inheritdoc />
    internal override async Task ForceDatabaseAsync(
        CancellationToken cancellationToken,
        bool seal = true
    )
    {
        Validate(cancellationToken);

        if (_reading)
        {
            throw Invalid("A private native capture must finish before its input reader opens.");
        }

        await EnsureTableAsync(cancellationToken)
            .ConfigureAwait(false);

        await FlushAsync(cancellationToken)
            .ConfigureAwait(false);

        _sealed |= seal;
    }

    private void Validate(
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _lease.Validate(Execution, cancellationToken);
    }

    /// <inheritdoc />
    public override async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var failure = await DisposeProjectionCopyAsync()
            .ConfigureAwait(false);

        if (_created
            && !(_createdInsideMarker
                && _boundary.MarkerRolledBack
                && _workspace.CreationRollsBackWithSavepoint))
        {
            DbCommand? command = null;

            try
            {
                // WHY: Only a completed native rollback with the matching engine profile proves
                // this post-marker object disappeared. Ordinary missing-table cleanup remains a fault.
                command = _lease.CreateCleanupCommand(
                    _workspace.DropTemporaryTableSql(_table),
                    CancellationToken.None);

                _ = await command
                    .ExecuteNonQueryAsync(CancellationToken.None)
                    .ConfigureAwait(false);

                _created = false;
            }
            catch (Exception cleanup)
            {
                failure = GraphReadCleanup.Combine(failure, cleanup);
            }

            failure = await GraphReadCleanup
                .CaptureAsync(command, failure)
                .ConfigureAwait(false);
        }

        // WHY: Clear each indexed direct-row buffer before releasing its retained-record accounting.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _direct.Count; index++)
        {
            Array.Clear(_direct[index].Values);
        }

        _direct.Clear();
        failure = GraphReadCleanup.Release(Execution, _directRetained + _databaseRetained, failure);
        _directRetained = 0;
        _databaseRetained = 0;
        GraphReadCleanup.Throw(failure);
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
