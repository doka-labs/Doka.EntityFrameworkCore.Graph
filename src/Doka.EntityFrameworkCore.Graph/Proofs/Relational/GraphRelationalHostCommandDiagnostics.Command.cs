namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalHostCommandDiagnostics
{
    /// <summary>Retains the original native command across the complete original interceptor aggregate.</summary>
    internal sealed class Command : IDisposable
    {
        private readonly DbCommand _command;
        private readonly Guid _identity;
        private readonly Loan _loan;
        private readonly Parameter[] _parameters;
        private readonly string _text;
        private readonly int _timeout;
        private readonly CommandType _type;
        private bool _disposed;
        private bool _ready;

        internal Command(
            Loan loan,
            DbCommand command,
            Guid identity,
            GraphRelationalHostProofPlatform platform
        )
        {
            _loan = loan;
            _command = command;
            _identity = identity;
            _text = command.CommandText;
            _type = command.CommandType;
            _timeout = command.CommandTimeout;
            var count = command.Parameters.Count;
            loan.Store.Execution.Retain(checked(count + 1L));

            try
            {
                _parameters = new Parameter[count];

                for (var index = 0; index < _parameters.Length; index++)
                {
                    var parameter = command.Parameters[index];

                    if (!platform.IsNativeParameter(parameter))
                    {
                        throw Invalid("The admitted EF save requires its actual native parameter objects.");
                    }

                    _parameters[index] = new Parameter(parameter);
                }
            }
            catch
            {
                loan.Store.Execution.Release(count + 1L);

                throw;
            }
        }

        /// <inheritdoc />
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Array.Clear(_parameters);
            _loan.Store.Execution.Release(_parameters.Length + 1L);
        }

        internal void ReadyReader(
            InterceptionResult<DbDataReader> result
        )
        {
            try
            {
                Ready(result.HasResult);
            }
            catch (Exception primary)
            {
                Failed(primary);

                if (result.HasResult)
                {
                    ReleaseRejected(result.Result);
                }

                throw;
            }
        }

        // WHY: Only rejection cleanup is asynchronous; cancellation cannot strand the intercepted reader.
        internal async Task ReadyReaderAsync(
            InterceptionResult<DbDataReader> result
        )
        {
            try
            {
                Ready(result.HasResult);
            }
            catch (Exception primary)
            {
                Failed(primary);

                if (result.HasResult)
                {
                    await ReleaseRejectedAsync(result.Result)
                        .ConfigureAwait(false);
                }

                throw;
            }
        }

        private void ReleaseRejected(
            DbDataReader? reader
        )
        {
            try
            {
                reader?.Dispose();
            }
            catch (Exception cleanup)
            {
                _loan.Store.Boundary.RecordCleanup(cleanup);
            }
        }

        private async Task ReleaseRejectedAsync(
            DbDataReader? reader
        )
        {
            try
            {
                if (reader is not null)
                {
                    await reader
                        .DisposeAsync()
                        .ConfigureAwait(false);
                }
            }
            catch (Exception cleanup)
            {
                _loan.Store.Boundary.RecordCleanup(cleanup);
            }
        }

        internal void Ready(

            // WHY: An interceptor must not suppress a selected Host save command.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
            bool suppressed
        )
        {
            if (suppressed)
            {
                throw Invalid("A selected Host save command cannot be suppressed by an interceptor.");
            }

            RequireActual(_command, _identity);
            _ready = true;
        }

        internal void Executed(
            DbCommand command,
            Guid identity,
            DbDataReader? reader
        )
        {
            RequireActual(command, identity);

            if (!_ready)
            {
                throw Invalid("The selected Host save has no genuine nonsuppressed native dispatch.");
            }

            _loan.Completed(this, reader);
        }

        internal void Failed(
            Exception failure
        ) => _loan.Failed(failure);

        private void RequireActual(
            DbCommand command,
            Guid identity
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var store = _loan.Store;
            store.ValidateHostFrame(
                store.Binding.Context,
                store.Execution,
                store.HostLease.Connection,
                store.Execution.CancellationToken);

            if (!ReferenceEquals(command, _command)
                || identity != _identity
                || !ReferenceEquals(command.Connection, store.HostLease.NativeConnection)
                || !ReferenceEquals(command.Transaction, store.HostLease.NativeTransaction)
                || command.CommandType != _type
                || command.CommandTimeout != _timeout
                || !StringComparer.Ordinal.Equals(command.CommandText, _text)
                || command.Parameters.Count != _parameters.Length)
            {
                throw Invalid("A Host callback changed the admitted native EF command or its original frame.");
            }

            for (var index = 0; index < _parameters.Length; index++)
            {
                if (!_parameters[index]
                    .Matches(command.Parameters[index]))
                {
                    throw Invalid("A Host callback changed the admitted native EF parameter envelope.");
                }
            }
        }

        private readonly struct Parameter
        {
            private readonly DbParameter _parameter;
            private readonly string _name;
            private readonly DbType _type;
            private readonly ParameterDirection _direction;
            private readonly int _size;
            private readonly byte _precision;
            private readonly byte _scale;

            private readonly bool _nullable;

            // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
            // ADO.NET exchange them as object.
            private readonly object? _value;

            internal Parameter(
                DbParameter parameter
            )
            {
                _parameter = parameter;
                _name = parameter.ParameterName;
                _type = parameter.DbType;
                _direction = parameter.Direction;
                _size = parameter.Size;
                _precision = parameter.Precision;
                _scale = parameter.Scale;
                _nullable = parameter.IsNullable;

                // WHY: Binary/array parameters can be changed in place without replacing their objects.
                // Other Host payload objects retain the stable-input prerequisite of the captured save.
                _value = parameter.Value is Array array
                    ? array.Clone()
                    : parameter.Value;
            }

            internal bool Matches(
                DbParameter parameter
            ) => ReferenceEquals(parameter, _parameter)
                && StringComparer.Ordinal.Equals(parameter.ParameterName, _name)
                && parameter.DbType == _type
                && parameter.Direction == _direction
                && parameter.Size == _size
                && parameter.Precision == _precision
                && parameter.Scale == _scale
                && parameter.IsNullable == _nullable
                && (_direction is ParameterDirection.Output or ParameterDirection.ReturnValue
                    || (_value, parameter.Value) switch
                    {
                        (Array first, Array second) => StructuralComparisons.StructuralEqualityComparer.Equals(
                            first,
                            second),
                        _ => Equals(_value, parameter.Value),
                    });
        }
    }
}
