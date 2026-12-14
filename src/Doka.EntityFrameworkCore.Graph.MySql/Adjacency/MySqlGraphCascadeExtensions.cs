namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Provides model-level protection for MySQL SQL-layer foreign key handling.</summary>
[PublicAPI]
public static class MySqlGraphCascadeExtensions
{
    /// <summary>Extends the host's EF model configuration.</summary>
    /// <param name="model">The model containing the adjacency mappings.</param>
    extension(
        ModelBuilder model
    )
    {
        /// <summary>Uses restrictive original keys and migration-managed cleanup.</summary>
        /// <remarks>
        /// Select this on MySQL when multiple cascading foreign keys point from an edge to the same parent.
        /// Apply the migration before use. The account must see the installed triggers. The configuration
        /// covers every adjacency mapping in this model and never changes the host's own foreign keys.
        /// </remarks>
        /// <returns>The same builder for further configuration.</returns>
        public ModelBuilder UseMySqlGraphCascadeGuards()
        {
            ArgumentNullException.ThrowIfNull(model);
            model.HasAnnotation(
                GraphAdjacencyDescriptor.GuardedOriginalProvider,
                MySqlGraphOperationQualification.ProviderName);

            return model;
        }
    }
}
