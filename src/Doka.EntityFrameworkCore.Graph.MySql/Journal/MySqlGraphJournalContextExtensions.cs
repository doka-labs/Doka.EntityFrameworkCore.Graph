namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Enables the opt-in MariaDB journal independently for each context lease.</summary>
[PublicAPI]
public static class MySqlGraphJournalContextExtensions
{
    /// <summary>Provides explicit journal activation for an individual context lease.</summary>
    /// <param name="context">The context that will own the mutation.</param>
    extension(
        DbContext context
    )
    {
        /// <summary>Requests journal qualification without executing DDL or opening a connection.</summary>
        /// <param name="definition">The installed journal mapping.</param>
        /// <remarks>
        /// Activate once per lease. Catalog qualification needs visibility of all nine original-table
        /// triggers and the mapped key and constraint metadata. Grant access to read both private
        /// tables and insert and delete capture registrations. Unqualified operations retain their
        /// ordinary execution path. A database permission error can still fail the operation.
        /// </remarks>
        public void EnableGraphJournal(
            MySqlGraphJournalDefinition definition
        )
        {
            ArgumentNullException.ThrowIfNull(context);
            ArgumentNullException.ThrowIfNull(definition);
            definition.Enable(context);
        }
    }
}
