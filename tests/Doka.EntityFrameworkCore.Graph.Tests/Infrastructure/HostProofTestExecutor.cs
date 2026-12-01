namespace Doka.EntityFrameworkCore.Graph.Tests;

internal sealed class HostProofTestExecutor : IBatchExecutor, IDisposable
{
    internal int Calls { get; private set; }
    internal int Disposals { get; private set; }
    internal Action? BeforeReturn { get; set; }
    internal IEnumerable<ModificationCommandBatch>? Batches { get; private set; }
    internal IRelationalConnection? Connection { get; private set; }
    internal CancellationToken Token { get; private set; }
    internal Task<int> ResultTask { get; set; } = Task.FromResult(17);

    public int Execute(
        IEnumerable<ModificationCommandBatch> commandBatches,
        IRelationalConnection connection
    )
    {
        Capture(commandBatches, connection, CancellationToken.None);

        return 17;
    }

    public Task<int> ExecuteAsync(
        IEnumerable<ModificationCommandBatch> commandBatches,
        IRelationalConnection connection,
        CancellationToken cancellationToken
    )
    {
        Capture(commandBatches, connection, cancellationToken);

        return ResultTask;
    }

    public void Dispose() => Disposals++;

    private void Capture(
        IEnumerable<ModificationCommandBatch> batches,
        IRelationalConnection connection,
        CancellationToken cancellationToken
    )
    {
        Calls++;
        Batches = batches;
        Connection = connection;
        Token = cancellationToken;
        BeforeReturn?.Invoke();
    }
}
