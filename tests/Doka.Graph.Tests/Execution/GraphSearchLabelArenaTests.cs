namespace Doka.Graph.Tests;

public sealed partial class GraphSearchLabelArenaTests
{
    private static GraphExecutionScope Scope(
        long maximum
    ) => new(
        new GraphQueryOptions { MaxRetainedSearchStates = maximum },
        timeProvider: null,
        observations: null,
        cancellationToken: TestContext.Current.CancellationToken);

    private static int Create(
        GraphSearchLabelArena<Payload> arena,
        string value,
        int parent = -1
    )
    {
        var reservation = arena.Reserve(parent);

        return arena.Commit(in reservation, new Payload(value));
    }

    private static Payload Construct(
        Exception failure
    ) => throw failure;

    private readonly record struct Payload(string Value);

    private sealed class TestClock : TimeProvider
    {
        internal long Ticks { get; set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Ticks;
    }
}
