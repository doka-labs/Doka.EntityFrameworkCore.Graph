namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphNativeMarkerDiagnostics
{
    private sealed partial class Forwarder
    {
        /// <inheritdoc />
        public override InterceptionResult CreatingSavepoint(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result
        )
        {
            var observation = _call.Before(
                MySqlGraphNativeMarkerAction.Create,
                transaction,
                eventData,
                after: false);

            using (observation)
            {
                var resultValue = _inner.CreatingSavepoint(transaction, eventData, result);
                observation.CompleteBefore(resultValue.IsSuppressed);

                return resultValue;
            }
        }

        /// <inheritdoc />
        public override void CreatedSavepoint(
            DbTransaction transaction,
            TransactionEventData eventData
        )
        {
            var observation = _call.Before(
                MySqlGraphNativeMarkerAction.Create,
                transaction,
                eventData,
                after: true);

            using (observation)
            {
                _inner.CreatedSavepoint(transaction, eventData);
                observation.CompleteAfter();
            }
        }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult> CreatingSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        )
        {
            var observation = _call.Before(
                MySqlGraphNativeMarkerAction.Create,
                transaction,
                eventData,
                after: false);

            try
            {
                var pending = _inner.CreatingSavepointAsync(transaction, eventData, result, cancellationToken);

                if (pending.IsCompletedSuccessfully)
                {
                    var resultValue = pending.Result;
                    observation.CompleteBefore(resultValue.IsSuppressed);
                    observation.Dispose();

                    return ValueTask.FromResult(resultValue);
                }

                return BeforeAsync(pending, observation);
            }
            catch
            {
                observation.Dispose();

                throw;
            }
        }

        /// <inheritdoc />
        public override Task CreatedSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            var observation = _call.Before(
                MySqlGraphNativeMarkerAction.Create,
                transaction,
                eventData,
                after: true);

            try
            {
                var pending = _inner.CreatedSavepointAsync(transaction, eventData, cancellationToken);

                if (pending.IsCompletedSuccessfully)
                {
                    observation.CompleteAfter();
                    observation.Dispose();

                    return pending;
                }

                return AfterAsync(pending, observation);
            }
            catch
            {
                observation.Dispose();

                throw;
            }
        }

        /// <inheritdoc />
        public override InterceptionResult RollingBackToSavepoint(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result
        )
        {
            var observation = _call.Before(
                MySqlGraphNativeMarkerAction.Rollback,
                transaction,
                eventData,
                after: false);

            using (observation)
            {
                var resultValue = _inner.RollingBackToSavepoint(transaction, eventData, result);
                observation.CompleteBefore(resultValue.IsSuppressed);

                return resultValue;
            }
        }

        /// <inheritdoc />
        public override void RolledBackToSavepoint(
            DbTransaction transaction,
            TransactionEventData eventData
        )
        {
            var observation = _call.Before(
                MySqlGraphNativeMarkerAction.Rollback,
                transaction,
                eventData,
                after: true);

            using (observation)
            {
                _inner.RolledBackToSavepoint(transaction, eventData);
                observation.CompleteAfter();
            }
        }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult> RollingBackToSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        )
        {
            var observation = _call.Before(
                MySqlGraphNativeMarkerAction.Rollback,
                transaction,
                eventData,
                after: false);

            try
            {
                var pending = _inner.RollingBackToSavepointAsync(transaction, eventData, result, cancellationToken);

                if (pending.IsCompletedSuccessfully)
                {
                    var resultValue = pending.Result;
                    observation.CompleteBefore(resultValue.IsSuppressed);
                    observation.Dispose();

                    return ValueTask.FromResult(resultValue);
                }

                return BeforeAsync(pending, observation);
            }
            catch
            {
                observation.Dispose();

                throw;
            }
        }

        /// <inheritdoc />
        public override Task RolledBackToSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            var observation = _call.Before(
                MySqlGraphNativeMarkerAction.Rollback,
                transaction,
                eventData,
                after: true);

            try
            {
                var pending = _inner.RolledBackToSavepointAsync(transaction, eventData, cancellationToken);

                if (pending.IsCompletedSuccessfully)
                {
                    observation.CompleteAfter();
                    observation.Dispose();

                    return pending;
                }

                return AfterAsync(pending, observation);
            }
            catch
            {
                observation.Dispose();

                throw;
            }
        }

        /// <inheritdoc />
        public override InterceptionResult ReleasingSavepoint(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result
        )
        {
            var observation = _call.Before(
                MySqlGraphNativeMarkerAction.Release,
                transaction,
                eventData,
                after: false);

            using (observation)
            {
                var resultValue = _inner.ReleasingSavepoint(transaction, eventData, result);
                observation.CompleteBefore(resultValue.IsSuppressed);

                return resultValue;
            }
        }

        /// <inheritdoc />
        public override void ReleasedSavepoint(
            DbTransaction transaction,
            TransactionEventData eventData
        )
        {
            var observation = _call.Before(
                MySqlGraphNativeMarkerAction.Release,
                transaction,
                eventData,
                after: true);

            using (observation)
            {
                _inner.ReleasedSavepoint(transaction, eventData);
                observation.CompleteAfter();
            }
        }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult> ReleasingSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        )
        {
            var observation = _call.Before(
                MySqlGraphNativeMarkerAction.Release,
                transaction,
                eventData,
                after: false);

            try
            {
                var pending = _inner.ReleasingSavepointAsync(transaction, eventData, result, cancellationToken);

                if (pending.IsCompletedSuccessfully)
                {
                    var resultValue = pending.Result;
                    observation.CompleteBefore(resultValue.IsSuppressed);
                    observation.Dispose();

                    return ValueTask.FromResult(resultValue);
                }

                return BeforeAsync(pending, observation);
            }
            catch
            {
                observation.Dispose();

                throw;
            }
        }

        /// <inheritdoc />
        public override Task ReleasedSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            var observation = _call.Before(
                MySqlGraphNativeMarkerAction.Release,
                transaction,
                eventData,
                after: true);

            try
            {
                var pending = _inner.ReleasedSavepointAsync(transaction, eventData, cancellationToken);

                if (pending.IsCompletedSuccessfully)
                {
                    observation.CompleteAfter();
                    observation.Dispose();

                    return pending;
                }

                return AfterAsync(pending, observation);
            }
            catch
            {
                observation.Dispose();

                throw;
            }
        }
    }
}
