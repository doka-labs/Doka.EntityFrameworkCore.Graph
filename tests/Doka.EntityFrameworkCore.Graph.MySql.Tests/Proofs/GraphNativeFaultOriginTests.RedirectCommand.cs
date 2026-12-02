namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeFaultOriginTests
{
    private sealed class RedirectCommand : DbCommandInterceptor
    {
        private readonly DbConnection _foreign;
        private readonly string _profile;

        public RedirectCommand(
            string profile,
            DbConnection foreign
        )
        {
            _profile = profile;
            _foreign = foreign;
        }

        internal bool Armed { get; set; }
        internal bool Triggered { get; private set; }
        internal int ReplacementDisposals { get; private set; }

        public override DbCommand CommandInitialized(
            CommandEndEventData eventData,
            DbCommand result
        )
        {
            if (Armed
                && !Triggered
                && _profile == "initialized"
                && result.CommandText == TargetSql)
            {
                Triggered = true;
                var replacement = _foreign.CreateCommand();
                replacement.CommandText = result.CommandText;
                replacement.Disposed += (_, _) => ReplacementDisposals++;

                return replacement;
            }

            return result;
        }

        public override InterceptionResult<int> NonQueryExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result
        )
        {
            Redirect(command, "sync-executing");

            return result;
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            Redirect(command, "async-executing");

            return ValueTask.FromResult(result);
        }

        private void Redirect(
            DbCommand command,
            string candidate
        )
        {
            if (Armed
                && !Triggered
                && _profile == candidate
                && command.CommandText == TargetSql)
            {
                Triggered = true;
                command.Transaction = null;
                command.Connection = _foreign;
            }
        }
    }
}
