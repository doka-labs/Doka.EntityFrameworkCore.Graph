namespace Doka.EntityFrameworkCore.Graph.Tests;

internal sealed class HostProofTestPreparer : ICommandBatchPreparer, IDisposable
{
    internal Func<IList<IUpdateEntry>, IUpdateAdapter, IEnumerable<ModificationCommandBatch>>? Prepare { get; set; }
    internal IEnumerable<ModificationCommandBatch> Result { get; set; } = Array.Empty<ModificationCommandBatch>();
    internal object? Entries { get; private set; }
    internal object? Adapter { get; private set; }
    internal object? Commands { get; private set; }
    internal bool More { get; private set; }
    internal int Resets { get; private set; }
    internal int Disposals { get; private set; }
    internal Task ResetTask { get; } = Task.CompletedTask;

    public IEnumerable<ModificationCommandBatch> BatchCommands(
        IList<IUpdateEntry> entries,
        IUpdateAdapter updateAdapter
    )
    {
        Entries = entries;
        Adapter = updateAdapter;

        return Prepare?.Invoke(entries, updateAdapter) ?? Result;
    }

    public IEnumerable<ModificationCommandBatch> CreateCommandBatches(
        IEnumerable<IReadOnlyModificationCommand> commandSet,
        bool moreCommandSets
    )
    {
        Commands = commandSet;
        More = moreCommandSets;

        return Result;
    }

    public void ResetState() => Resets++;

    public Task ResetStateAsync(
        CancellationToken cancellationToken
    )
    {
        Resets++;

        return ResetTask;
    }

    public void Dispose() => Disposals++;
}
