namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Rejects accidental network IO in offline native-metadata controls.</summary>
internal sealed class OfflineConnectionGuard : DbConnectionInterceptor
{
    public override InterceptionResult ConnectionOpening(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result
    ) => throw new InvalidOperationException("The native width metadata control attempted database IO.");

    public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default
    ) => throw new InvalidOperationException("The native width metadata control attempted database IO.");
}
