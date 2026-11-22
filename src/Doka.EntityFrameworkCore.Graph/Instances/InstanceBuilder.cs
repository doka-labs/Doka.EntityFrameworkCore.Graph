namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes instance identity and explicitly chosen graph ownership over a host source.</summary>
/// <typeparam name="TEntity">The existing EF-mapped host row or explicitly selected host entity type.</typeparam>
/// <remarks>Records typed model declarations. Finalization qualifies them against the completed host model.</remarks>
[PublicAPI]
public class InstanceBuilder<TEntity>
    : GraphSourceBuilder<InstanceBuilder<TEntity>, TEntity>
    where TEntity : class
{
    internal InstanceBuilder(
        GraphSourceDeclaration source
    ) : base(source) { }

    /// <summary>Explicitly selects graph ownership for instance lifecycle operations.</summary>
    /// <returns>This builder for fluent declaration composition.</returns>
    public InstanceBuilder<TEntity> GraphOwned()
    {
        Source.GraphOwned = true;

        return this;
    }
}
