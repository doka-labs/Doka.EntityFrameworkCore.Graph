namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Exposes fresh native evidence produced under the original still-owned scope.</summary>
internal interface IGraphRelationalMutationWitness
{
    /// <summary>Gets transaction activity sampled by the native cleanup probe, independently of address
    /// compatibility.</summary>
    bool Active { get; }

    /// <summary>Gets the binding-validation failure observed on the sampled transaction.</summary>
    Exception? AddressFailure { get; }
}
