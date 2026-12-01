namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeInstalledStageDomainTests
{
    private sealed class OwnershipFault : DbCommandInterceptor
    {
        private readonly string _mode;
        private readonly Exception _primary;
        private readonly Exception _secondary;

        public OwnershipFault(
            string mode,
            Exception primary,
            Exception secondary
        )
        {
            _mode = mode;
            _primary = primary;
            _secondary = secondary;
        }

        internal bool Armed { get; set; }
        internal bool Entered { get; private set; }
        internal string Owner { get; set; } = string.Empty;
        internal string Rows { get; set; } = string.Empty;

        private bool Claim(
            DbCommand command
        ) => Armed
            && command.CommandText.StartsWith($$"""INSERT INTO {{Owner}} """, StringComparison.Ordinal);

        public override DbCommand CommandInitialized(
            CommandEndEventData eventData,
            DbCommand result
        )
        {
            if (Claim(result)
                && _mode is "mutate-input")
            {
                Entered = true;
                Assert.Single(result.Parameters.Cast<DbParameter>())
                    .Value = Guid.NewGuid();
            }

            return result;
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Claim(command)
                && _mode is "suppress-claim")
            {
                Entered = true;
                return ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(1));
            }

            if (Armed
                && _mode is "primary-cleanup"
                && command.CommandText.StartsWith(
                    $$"""DELETE FROM {{Rows}} """,
                    StringComparison.Ordinal))
            {
                throw _secondary;
            }

            if (Armed
                && _mode is "suppress-owner-delete"
                && command.CommandText.StartsWith($$"""DELETE FROM {{Owner}} """, StringComparison.Ordinal))
            {
                Entered = true;
                return ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(1));
            }

            return ValueTask.FromResult(result);
        }

        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Claim(command))
            {
                return ValueTask.FromResult(result);
            }

            Entered = true;
            if (_mode is "throw-claim" or "primary-cleanup")
            {
                throw _primary;
            }

            return ValueTask.FromResult(
                _mode is "forge-result"
                    ? 37
                    : result);
        }
    }
}
