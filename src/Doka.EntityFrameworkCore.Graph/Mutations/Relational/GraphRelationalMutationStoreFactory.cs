namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Creates the native storage owner used by shared mutation semantics.</summary>
internal abstract class GraphRelationalMutationStoreFactory
{
    /// <summary>Gets the actual registered EF database provider name.</summary>
    internal abstract string ProviderName { get; }

    /// <summary>Creates an empty native evidence owner before opening can fail.</summary>
    internal abstract GraphRelationalMutationBoundary CreateBoundary();

    /// <summary>Acquires one original Host transaction without saving or committing Host work.</summary>
    internal abstract ValueTask<GraphRelationalMutationStore> OpenAsync(
        GraphBinding binding,
        GraphInstanceKey graphKey,
        GraphExecutionScope execution,
        GraphRelationalMutationBoundary boundary,
        CancellationToken cancellationToken
    );
}
