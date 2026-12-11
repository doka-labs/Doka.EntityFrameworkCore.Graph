namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask members of this interface keep ValueTask. Implementations return without a database round trip
// when a step has nothing to do or its state is already captured. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B.
/// <summary>Creates a native scope bound to this exact binding, budget and boundary evidence owner.</summary>
internal interface IGraphRelationalMutationScopeFactory<TScope>
{
    /// <summary>Opens the provider's actual protected mutation scope without committing Host work.</summary>
    ValueTask<TScope> OpenAsync(
        GraphBinding binding,
        GraphExecutionScope execution,
        GraphRelationalMutationBoundary boundary,
        CancellationToken cancellationToken
    );
}
