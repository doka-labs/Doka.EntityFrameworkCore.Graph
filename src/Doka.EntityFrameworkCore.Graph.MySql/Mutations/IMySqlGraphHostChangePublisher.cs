namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Uses the active typed direct-result owner without runtime generic dispatch.</summary>
internal interface IMySqlGraphHostChangePublisher
{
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
