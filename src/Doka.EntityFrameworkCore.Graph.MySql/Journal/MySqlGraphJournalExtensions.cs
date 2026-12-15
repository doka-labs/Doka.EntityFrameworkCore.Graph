namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Installs the opt-in MariaDB journal.</summary>
[PublicAPI]
public static class MySqlGraphJournalExtensions
{
    /// <summary>Provides the journal migration operations for a MariaDB host.</summary>
    /// <param name="migrationBuilder">The migration that owns the physical graph tables.</param>
    extension(
        MigrationBuilder migrationBuilder
    )
    {
        /// <summary>Creates the private journal tables and nine transactional change triggers.</summary>
        /// <param name="definition">The physical mapping of the existing graph.</param>
        /// <remarks>
        /// Run under exclusive schema maintenance on MariaDB. The first command checks the physical
        /// schema and all existing graph references. It rejects missing parents before creating any
        /// journal object. Installation requires access to the graph rows and catalog, table creation
        /// and trigger privileges. MariaDB DDL can commit each statement independently.
        /// Execute each migration command intact, including compound statements and trigger bodies.
        /// All writers must enforce foreign keys and uniqueness. Reserve the private tables and
        /// triggers for Graph. Do not truncate, shadow or alter participating tables during use.
        /// </remarks>
        public void InstallGraphJournal(
            MySqlGraphJournalDefinition definition
        )
        {
            ArgumentNullException.ThrowIfNull(migrationBuilder);
            ArgumentNullException.ThrowIfNull(definition);

            foreach (var statement in definition.InstallSql)
            {
                migrationBuilder.Sql(statement);
            }
        }

        /// <summary>Drops the triggers before the journal tables during exclusive schema maintenance.</summary>
        /// <param name="definition">The definition used during installation.</param>
        public void RemoveGraphJournal(
            MySqlGraphJournalDefinition definition
        )
        {
            ArgumentNullException.ThrowIfNull(migrationBuilder);
            ArgumentNullException.ThrowIfNull(definition);

            foreach (var statement in definition.RemoveSql)
            {
                migrationBuilder.Sql(statement);
            }
        }
    }
}
