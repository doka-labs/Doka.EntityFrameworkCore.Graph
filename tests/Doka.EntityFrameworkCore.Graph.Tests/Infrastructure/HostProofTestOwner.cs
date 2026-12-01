namespace Doka.EntityFrameworkCore.Graph.Tests;

internal sealed class HostProofTestOwner : GraphHostProofSaveOwner
{
    internal int Begins { get; private set; }
    internal int Ends { get; private set; }
    internal Exception? Primary { get; private set; }
    internal List<Exception> Cleanup { get; } = [];
    internal Exception? ValidationFailure { get; init; }
    internal Exception? EndFailure { get; init; }

    internal override void ValidateFrame(
        GraphContextRental rental,
        GraphExecutionScope execution,
        IRelationalConnection connection
    )
    {
        rental.Validate();

        if (ValidationFailure is { } failure)
        {
            throw failure;
        }
    }

    internal override void BeginEfChild() => Begins++;

    internal override void EndEfChild()
    {
        Ends++;

        if (EndFailure is { } failure)
        {
            throw failure;
        }
    }

    internal override void RecordPrimary(
        Exception primary
    ) => Primary = primary;

    internal override void RecordCleanup(
        Exception cleanup
    ) => Cleanup.Add(cleanup);
}
