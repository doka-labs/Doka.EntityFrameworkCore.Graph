namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask members of this interface keep ValueTask. Implementations return without a database round trip
// when a step has nothing to do or its state is already captured. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B.
/// <summary>Uses the active typed direct-result owner without runtime generic dispatch.</summary>
internal interface IMySqlGraphHostChangePublisher
{
    Task PublishHostPairsAsync(
        MySqlGraphWriteProtection protection,
        (string Source, string Target)[] pairs,
        GraphDirectEdgeChangeKind kind,
        CancellationToken cancellationToken
    );

    ValueTask<IMySqlGraphHostEdgeBefore?> CaptureHostBeforeAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphWriteProtection.ProtectedRow before,
        CancellationToken cancellationToken
    );

    ValueTask PublishHostChangeAsync(
        MySqlGraphWriteProtection protection,
        IMySqlGraphHostEdgeBefore? before,
        MySqlGraphWriteProtection.ProtectedRow? current,
        CancellationToken cancellationToken
    );
}
