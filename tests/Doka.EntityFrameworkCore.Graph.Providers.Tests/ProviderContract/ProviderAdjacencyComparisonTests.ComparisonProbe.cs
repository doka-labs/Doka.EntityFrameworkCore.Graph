namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderAdjacencyComparisonTests
{
    private sealed class ComparisonProbe : DbCommandInterceptor
    {
        internal static ComparisonProbe Shared { get; } = new();

        public override ValueTask<InterceptionResult<DbDataReader>>
            ReaderExecutingAsync(
                DbCommand command,
                CommandEventData eventData,
                InterceptionResult<DbDataReader> result,
                CancellationToken cancellationToken = default
            )
        {
            Observe(command, eventData.Context, "reader");

            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<int>>
            NonQueryExecutingAsync(
                DbCommand command,
                CommandEventData eventData,
                InterceptionResult<int> result,
                CancellationToken cancellationToken = default
            )
        {
            Observe(command, eventData.Context, "nonquery");

            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<object>>
            ScalarExecutingAsync(
                DbCommand command,
                CommandEventData eventData,
                InterceptionResult<object> result,
                CancellationToken cancellationToken = default
            )
        {
            Observe(command, eventData.Context, "scalar");

            return ValueTask.FromResult(result);
        }

        private static void Observe(
            DbCommand command,
            DbContext? context,
            string kind
        )
        {
            if (context is ComparisonContext comparison)
            {
                // WHY: One static interceptor avoids a new singleton service-provider profile per case.
                // Observation state belongs to the actual executing context, not an ambient request cache.
                comparison.Commands.Enqueue(new Command(kind, command.CommandText, command.Parameters.Count));
            }
        }
    }
}
