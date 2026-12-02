namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCurrentPointVisibilityTests
{
    /// <summary>Observes actual EF reader dispatch and completion without altering command or reader.</summary>
    private sealed class ReaderCommands : DbCommandInterceptor
    {
        private readonly List<object> _commands = [];
        private bool _active;

        internal IReadOnlyList<object> Commands => _commands.AsReadOnly();

        internal void Begin()
        {
            _commands.Clear();
            _active = true;
        }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            Capture(command, "executing", eventData.CommandId, eventData.CommandSource);

            return ValueTask.FromResult(result);
        }

        /// <inheritdoc />
        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            Capture(command, "executed", eventData.CommandId, eventData.CommandSource);

            return ValueTask.FromResult(result);
        }

        /// <inheritdoc />
        public override Task CommandFailedAsync(
            DbCommand command,
            CommandErrorEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            Capture(command, "failed", eventData.CommandId, eventData.CommandSource);

            return Task.CompletedTask;
        }

        private void Capture(
            DbCommand command,
            string stage,
            Guid commandId,
            CommandSource source
        )
        {
            if (!_active)
            {
                return;
            }

            var parameters = new object[command.Parameters.Count];

            for (var index = 0; index < parameters.Length; index++)
            {
                var parameter = command.Parameters[index];
                var value = parameter.Value;
                parameters[index] = new
                {
                    parameter.ParameterName,
                    type = parameter.DbType.ToString(),
                    parameter.Size,
                    value = value switch
                    {
                        null or DBNull => null,
                        byte or sbyte or short or ushort or int or uint or long or ulong => value,
                        _ => value.GetType()
                            .FullName,
                    },
                };
            }

            _commands.Add(
                new
                {
                    stage,
                    commandId,
                    source = source.ToString(),
                    command.CommandText,
                    parameters,
                });
        }
    }
}
