namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Borrows the already qualified terminal session for an optional native composed-result basis.</summary>
internal sealed class GraphQueryPageBasisPlatform
{
    private readonly DbConnection _connection;
    private readonly DbTransaction? _transaction;
    private readonly Action<CancellationToken> _validate;
    private readonly Action<CancellationToken> _validateCleanup;

    internal GraphQueryPageBasisPlatform(
        DbContext context,
        GraphExecutionScope execution,
        Action<CancellationToken> validate,
        Action<CancellationToken> validateCleanup,
        Func<string, string, string> create,
        Func<string, string> drop,
        Func<string, string> count,
        bool numericOrderOnly = false,
        Func<IQueryable, bool>? canCopyDirect = null,
        Func<IQueryable, CancellationToken, ValueTask<bool>>? canRepeatHostRows = null,
        bool requestIndex = false,
        Func<IReadOnlyList<GraphNativeValueFacts>, bool>? canIndex = null,
        Func<string, string, IReadOnlyList<string>, string>? createIndexed = null,
        Func<string, IReadOnlyList<string>, string>? createOrderIndex = null
    )
    {
        Context = context;
        Execution = execution;
        _validate = validate;
        _validateCleanup = validateCleanup;
        _connection = context.Database.GetDbConnection();
        _transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        Create = create;
        Drop = drop;
        Count = count;
        NumericOrderOnly = numericOrderOnly;
        CanCopyDirect = canCopyDirect;
        CanRepeatHostRows = canRepeatHostRows;
        RequestIndex = requestIndex;
        CanIndex = canIndex;
        CreateIndexed = createIndexed;
        CreateOrderIndex = createOrderIndex;
        Sql = context.GetService<ISqlGenerationHelper>();
    }

    internal DbContext Context { get; }
    internal GraphExecutionScope Execution { get; }
    internal ISqlGenerationHelper Sql { get; }
    internal Func<string, string, string> Create { get; }
    internal Func<string, string> Drop { get; }
    internal Func<string, string> Count { get; }
    internal bool NumericOrderOnly { get; }

    internal Func<IQueryable, bool>? CanCopyDirect { get; }

    // WHY: The MySQL callback returns the measured ValueTask<bool> of HasMaterializedHostColumnsAsync unchanged; a
    // Task<bool> delegate would allocate on every synchronous completion.
    internal Func<IQueryable, CancellationToken, ValueTask<bool>>? CanRepeatHostRows { get; }
    internal bool RequestIndex { get; }
    internal Func<IReadOnlyList<GraphNativeValueFacts>, bool>? CanIndex { get; }
    internal Func<string, string, IReadOnlyList<string>, string>? CreateIndexed { get; }
    internal Func<string, IReadOnlyList<string>, string>? CreateOrderIndex { get; }

    internal void Validate(
        CancellationToken cancellationToken,
        bool cleanup = false
    )
    {
        if (cleanup)
        {
            _validateCleanup(cancellationToken);
        }
        else
        {
            _validate(cancellationToken);
        }

        if (!ReferenceEquals(Context.Database.GetDbConnection(), _connection)
            || !ReferenceEquals(Context.Database.CurrentTransaction?.GetDbTransaction(), _transaction)
            || _connection.State is not ConnectionState.Open)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.SessionChanged,
                "The composed result basis lost its original native read session.");
        }
    }

    internal DbCommand Command(
        string text,
        bool cleanup = false
    )
    {
        Validate(CancellationToken.None, cleanup);
        var command = _connection.CreateCommand();
        try
        {
            command.Transaction = _transaction;
            command.CommandText = text;

            if (Context.Database.GetCommandTimeout() is { } timeout)
            {
                command.CommandTimeout = timeout;
            }

            return command;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(GraphReadCleanup.Capture(command, primary));

            throw;
        }
    }
}
