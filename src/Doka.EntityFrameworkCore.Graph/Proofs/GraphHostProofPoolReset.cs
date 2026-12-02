namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Forwards pool reset without returning the disposable state through a second DI alias.</summary>
internal sealed class GraphHostProofPoolReset : IResettableService
{
    public GraphHostProofPoolReset(
        GraphHostProofScopeState state
    )
    {
        State = state;
    }

    /// <summary>Gets the single disposable state owner to which this nondisposable adapter forwards.</summary>
    internal GraphHostProofScopeState State { get; }

    /// <inheritdoc />
    public void ResetState() => State.ResetState();

    /// <inheritdoc />
    public Task ResetStateAsync(
        CancellationToken cancellationToken
    ) => State.ResetStateAsync(cancellationToken);
}
