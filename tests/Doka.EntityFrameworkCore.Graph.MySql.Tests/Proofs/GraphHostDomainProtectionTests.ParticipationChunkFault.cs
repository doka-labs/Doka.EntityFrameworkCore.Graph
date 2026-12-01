namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostDomainProtectionTests
{
    /// <summary>Injects a later ordinary-query fault or a deliberately uncoordinated actual owner rewrite.</summary>
    private sealed class ParticipationChunkFault : DbCommandInterceptor
    {
        private readonly string _mode;

        public ParticipationChunkFault(
            string mode
        )
        {
            _mode = mode;
        }

        internal bool Armed { get; set; }
        internal int Snapshots { get; private set; }
        internal Action? RecordEffect { get; set; }

        internal Exception LaterFailure { get; } =
            new InvalidOperationException("Injected later participation failure.");

        /// <inheritdoc />
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Armed
                || !command.CommandText.Contains("EXISTS", StringComparison.Ordinal)
                || !command.CommandText.Contains("HostProofOwners", StringComparison.Ordinal)
                || command.CommandText.Contains("FOR UPDATE", StringComparison.Ordinal))
            {
                return result;
            }

            Snapshots++;

            if (Snapshots == 2
                && _mode is "later-fault")
            {
                throw LaterFailure;
            }

            if (Snapshots == 2
                && _mode is "anchor-change")
            {
                var recordEffect = RecordEffect
                    ?? throw new InvalidOperationException("The adversarial writer has no actual boundary sink.");

                var connection = command.Connection
                    ?? throw new InvalidOperationException("The ordinary projection lost its native connection.");

                await using var update = connection.CreateCommand();
                update.Transaction = command.Transaction
                    ?? throw new InvalidOperationException("The ordinary projection lost its actual Host transaction.");

                update.CommandText = "UPDATE `HostProofOwners` SET `Revision` = 1 WHERE `Id` = 7";

                // WHY: This intentionally violates coordinated writer admission to prove that
                // a second subset cannot silently replace the already captured original B.
                recordEffect();
                await update.ExecuteNonQueryAsync(cancellationToken);
            }

            return result;
        }
    }
}
