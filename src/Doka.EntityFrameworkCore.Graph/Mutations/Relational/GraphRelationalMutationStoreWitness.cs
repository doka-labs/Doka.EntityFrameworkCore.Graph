namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains fresh same-scope native facts without turning inactivity into rollback proof.</summary>
internal abstract class GraphRelationalMutationStoreWitness : IGraphRelationalMutationWitness
{
    /// <inheritdoc />
    public abstract bool Active { get; }

    /// <inheritdoc />
    public abstract Exception? AddressFailure { get; }
}
