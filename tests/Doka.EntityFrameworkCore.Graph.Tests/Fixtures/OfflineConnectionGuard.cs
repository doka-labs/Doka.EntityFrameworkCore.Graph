namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class OfflineConnectionGuard : DbConnectionInterceptor
{
    public int OpenAttempts { get; private set; }

    public override InterceptionResult ConnectionOpening(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result
    )
    {
        OpenAttempts++;
        throw new InvalidOperationException("An offline graph acceptance test attempted a database connection.");
    }

    public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default
    )
    {
        OpenAttempts++;
        throw new InvalidOperationException("An offline graph acceptance test attempted a database connection.");
    }
}
