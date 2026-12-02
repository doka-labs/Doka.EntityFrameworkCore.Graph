namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Validates actual borrowed native ownership without reacquiring or querying a participant.</summary>
internal interface IGraphQueryReadParticipant
{
    void Validate(
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    );
}
