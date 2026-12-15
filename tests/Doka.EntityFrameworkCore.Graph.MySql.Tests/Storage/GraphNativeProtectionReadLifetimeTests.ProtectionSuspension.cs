namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeProtectionReadLifetimeTests
{
    private sealed class ProtectionSuspension : DbCommandInterceptor
    {
        private readonly CancellationToken _cleanupToken;
        private readonly string _phase;

        private DbCommand? _observedCommand;

        public ProtectionSuspension(
            string phase,
            CancellationToken cleanupCancellationToken
        )
        {
            _phase = phase;
            _cleanupToken = cleanupCancellationToken;
        }

        internal string? TableAddress { get; set; }
        internal string Path { get; set; } = "range";
        internal bool Armed { get; set; }
        internal bool NativeCommand { get; private set; }
        internal int Calls { get; private set; }
        internal DbDataReader? NativeReader { get; private set; }

        internal TaskCompletionSource<bool> Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal TaskCompletionSource<bool> Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed
                && TableAddress is { } address
                && GraphStatementText
                    .WithoutSortSetting(command.CommandText)
                    .StartsWith("SELECT ", StringComparison.Ordinal)
                && command.CommandText.Contains($$""" FROM {{address}}""", StringComparison.Ordinal)
                && command.CommandText.Contains(" FOR UPDATE", StringComparison.Ordinal)
                && MatchesRead(GraphStatementText.WithoutSortSetting(command.CommandText)))
            {
                _observedCommand = command;
                NativeCommand = command is MySqlCommand;

                if (_phase == "executing")
                {
                    Armed = false;
                    Calls++;
                    Entered.TrySetResult(true);
                    await Release.Task.WaitAsync(cancellationToken);
                }
            }

            return result;
        }

        private bool MatchesRead(
            string sql
        ) => Path switch
        {
            "page" => sql.StartsWith("SELECT `maximum`.*", StringComparison.Ordinal),
            "payload" => sql.StartsWith("SELECT `bounded`.*", StringComparison.Ordinal),
            _ => sql.EndsWith(" FOR UPDATE", StringComparison.Ordinal),
        };

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (ReferenceEquals(command, _observedCommand))
            {
                NativeReader = result;
            }

            return ValueTask.FromResult(result);
        }

        public override async ValueTask<InterceptionResult> DataReaderClosingAsync(
            DbCommand command,
            DataReaderClosingEventData eventData,
            InterceptionResult result
        )
        {
            if (_phase == "cleanup"
                && Armed
                && ReferenceEquals(command, _observedCommand))
            {
                Armed = false;
                Calls++;
                Entered.TrySetResult(true);
                await Release.Task.WaitAsync(_cleanupToken);
            }

            return result;
        }
    }
}
