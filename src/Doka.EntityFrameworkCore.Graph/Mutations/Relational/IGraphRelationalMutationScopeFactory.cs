namespace Doka.EntityFrameworkCore.Graph;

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
