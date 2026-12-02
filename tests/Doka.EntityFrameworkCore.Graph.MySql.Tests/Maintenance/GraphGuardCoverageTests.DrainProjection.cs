namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    /// <summary>Observes authentic fixed projections or attempts one explicitly tested invalid rewrite.</summary>
    private sealed class DrainProjection : DbCommandInterceptor
    {
        private readonly string _indexHint;
        private readonly bool _rewrite;

        public DrainProjection(
            bool rewrite,
            string indexHint
        )
        {
            _rewrite = rewrite;
            _indexHint = indexHint;
        }

        internal string WideColumns { get; set; } = string.Empty;
        internal string Sql { get; private set; } = string.Empty;
        internal int FieldCount { get; private set; }
        internal string[] FieldNames { get; private set; } = [];
        internal int RowsRead { get; private set; }
        internal bool Rewritten { get; private set; }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText.StartsWith("SELECT ", StringComparison.Ordinal)
                && command.CommandText.Contains(
                    $$"""
                     FROM `MaintNodes` {{_indexHint}} (
                    """,
                    StringComparison.Ordinal)
                && command.CommandText.EndsWith(" FOR UPDATE", StringComparison.Ordinal))
            {
                if (_rewrite)
                {
                    command.CommandText = $$"""SELECT {{WideColumns}}{{command.CommandText[8..]}}""";
                    Rewritten = true;
                }

                Sql = command.CommandText;
            }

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
            if (command.CommandText == Sql)
            {
                FieldCount = result.FieldCount;
                FieldNames = new string[result.FieldCount];

                for (var index = 0; index < FieldNames.Length; index++)
                {
                    FieldNames[index] = result.GetName(index);
                }

                return ValueTask.FromResult<DbDataReader>(new MaintenanceReader(result, onRow: () => RowsRead++));
            }

            return ValueTask.FromResult(result);
        }
    }
}
