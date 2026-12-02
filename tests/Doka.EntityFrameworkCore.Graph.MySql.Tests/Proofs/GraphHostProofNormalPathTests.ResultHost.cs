namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofNormalPathTests
{
    private sealed class ResultHost
        : DbCommandInterceptor
    {
        private readonly long _completed;
        private readonly List<string> _events;
        private readonly string _name;
        private readonly long _supplied;

        public ResultHost(
            string name,
            List<string> events,
            long supplied,
            long completed
        )
        {
            _name = name;
            _events = events;
            _supplied = supplied;
            _completed = completed;
        }

        internal List<object?> Inputs { get; } = new(2);
        internal List<CancellationToken> Tokens { get; } = new(2);

        public override InterceptionResult<object> ScalarExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<object> result
        ) => Executing(result, CancellationToken.None);

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<object> result,
            CancellationToken cancellationToken = default
        ) => ValueTask.FromResult(Executing(result, cancellationToken));

        // WHY: The member keeps the nullable signature of the contract it implements.
        // ReSharper disable once ReturnTypeCanBeNotNullable
        public override object? ScalarExecuted(
            DbCommand command,
            CommandExecutedEventData eventData,
            object? result
        ) => Executed(result, CancellationToken.None);

        public override ValueTask<object?> ScalarExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            object? result,
            CancellationToken cancellationToken = default
        ) => ValueTask.FromResult<object?>(Executed(result, cancellationToken));

        private InterceptionResult<object> Executing(
            InterceptionResult<object> result,
            CancellationToken cancellationToken
        )
        {
            _events.Add(_name + ":executing");
            Inputs.Add(
                result.HasResult
                    ? result.Result
                    : "unsuppressed");

            Tokens.Add(cancellationToken);

            return InterceptionResult<object>.SuppressWithResult(_supplied);
        }

        private long Executed(
            object? result,
            CancellationToken cancellationToken
        )
        {
            _events.Add(_name + ":executed");
            Inputs.Add(result);
            Tokens.Add(cancellationToken);

            return _completed;
        }
    }
}
