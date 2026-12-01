namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class GraphNodeIndexKeyOrder
{
    private static readonly ConditionalWeakTable<GraphRelationalReadSession, Lazy<Task<string>>> s_encodings = new();

    /// <summary>Captures actual SQLite encoding once inside the caller's qualified native session.</summary>
    internal static async ValueTask<string> ReadSqliteEncodingAsync(
        GraphRelationalReadSession session,
        CancellationToken cancellationToken
    )
    {
        session.Validate(session.Execution, cancellationToken);

        if (session.Context.Database.ProviderName is not "Microsoft.EntityFrameworkCore.Sqlite")
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "SQLite text encoding proof requires the qualified SQLite read session.");
        }

        // WHY: Encoding is immutable for an existing SQLite database; one same-session probe qualifies all keys.
        var cached = s_encodings.GetValue(
            session,
            owner => new Lazy<Task<string>>(
                () => ProbeSqliteEncodingAsync(owner, cancellationToken),
                LazyThreadSafetyMode.ExecutionAndPublication));

        var encoding = await cached
            .Value
            .WaitAsync(cancellationToken)
            .ConfigureAwait(false);

        session.Validate(session.Execution, cancellationToken);

        return encoding;
    }

    private static async Task<string> ProbeSqliteEncodingAsync(
        GraphRelationalReadSession session,
        CancellationToken cancellationToken
    )
    {
        session.Validate(session.Execution, cancellationToken);
        var context = session.Context;
        var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        await using var commandDisposal = command.ConfigureAwait(false);

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();

        if (context.Database.GetCommandTimeout() is { } timeout)
        {
            command.CommandTimeout = timeout;
        }

        command.CommandText = "PRAGMA main.encoding";
        var value = await command
            .ExecuteScalarAsync(cancellationToken)
            .ConfigureAwait(false);

        session.Validate(session.Execution, cancellationToken);

        return value is string encoding and ("UTF-8" or "UTF-16le" or "UTF-16be")
            ? encoding
            : throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "The SQLite session returned an unqualified database encoding.");
    }
}
