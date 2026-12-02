namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    /// <summary>Wraps exactly one productive native acquisition reader after its command executes.</summary>
    private sealed class AcquisitionReaderFault
        : DbCommandInterceptor
    {
        private readonly Exception _cleanupFailure;
        private readonly bool _isMariaDb;
        private readonly Exception? _readFailure;
        private readonly string _stage;

        private bool _headerRead;

        public AcquisitionReaderFault(
            string stage,
            Exception? readFailure,
            Exception cleanupFailure,
            bool isMariaDb
        )
        {
            _stage = stage;
            _readFailure = readFailure;
            _cleanupFailure = cleanupFailure;
            _isMariaDb = isMariaDb;
        }

        internal bool Armed { get; set; }
        internal MaintenanceReader? Reader { get; private set; }

        /// <inheritdoc />
        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            var sql = command.CommandText;

            if (Armed
                && sql.Contains("FROM `Maint_Scope` WHERE", StringComparison.Ordinal)
                && sql.EndsWith(" FOR UPDATE", StringComparison.Ordinal))
            {
                _headerRead = true;
            }

            var match = _stage switch
            {
                "drain" => sql.StartsWith(
                        $$"""
                        SELECT 1 FROM `MaintNodes` {{(_isMariaDb
                            ? "FORCE INDEX"
                            : "USE INDEX")}} (
                        """,
                        StringComparison.Ordinal)
                    && sql.EndsWith(" FOR UPDATE", StringComparison.Ordinal),
                "header-unique" => _headerRead
                    && sql.Contains("information_schema.STATISTICS", StringComparison.Ordinal)
                    && command
                        .Parameters
                        .Cast<DbParameter>()
                        .Any(parameter => parameter.Value is "Maint_Scope"),
                "header-row" => sql.Contains("FROM `Maint_Scope` WHERE", StringComparison.Ordinal)
                    && sql.EndsWith(" FOR UPDATE", StringComparison.Ordinal),
                "generations" => sql.StartsWith("SELECT `Generation`, `ShapeFormat`", StringComparison.Ordinal),
                "same-physical" => sql.StartsWith("SELECT 1 FROM `MaintNodes` WHERE", StringComparison.Ordinal),

                // WHY: Raw SQL can wrap between CROSS and JOIN; match both node aliases so layout cannot skip
                // the intended reader failure injection.
                "same-node" => sql.Contains("FROM `MaintNodes` AS `first`", StringComparison.Ordinal)
                    && sql.Contains("JOIN `MaintNodes` AS `second`", StringComparison.Ordinal),
                "literal" => IsLiteralEquality(sql),
                _ => false,
            };

            if (Armed
                && Reader is null
                && match)
            {
                Reader = new MaintenanceReader(result, _readFailure, _cleanupFailure);

                return ValueTask.FromResult<DbDataReader>(Reader);
            }

            return ValueTask.FromResult(result);
        }
    }
}
