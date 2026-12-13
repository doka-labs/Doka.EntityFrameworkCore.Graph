namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Configures transactional change capture for a MariaDB graph.</summary>
[PublicAPI]
public static class MariaDbGraphModelBuilderExtensions
{
    /// <summary>Extends a typed graph declaration with MariaDB journal storage.</summary>
    /// <typeparam name="TGraph">The mapped graph access type.</typeparam>
    /// <param name="graph">The graph declaration.</param>
    extension<TGraph>(
        GraphModelBuilder<TGraph> graph
    )
        where TGraph : GraphAccess
    {
        /// <summary>Includes the journal in EF migrations and requests capture for eligible mutation groups.</summary>
        /// <returns>The same builder for further configuration.</returns>
        /// <remarks>
        /// Select one simple directed graph per database. Apply migrations before use. The two private
        /// tables and nine triggers affect all writers. Runtime checks still qualify every operation.
        /// Unsupported requests use the full comparison. EnsureCreated does not apply migrations.
        /// </remarks>
        /// <exception cref="ArgumentNullException">The graph builder is null.</exception>
        public GraphModelBuilder<TGraph> UseMariaDbChangeJournal()
        {
            ArgumentNullException.ThrowIfNull(graph);
            graph.Declaration.RequireMariaDbJournal = true;

            return graph;
        }
    }
}
