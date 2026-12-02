namespace Doka.Graph.Tests;

/// <summary>Checks shared query budgets with deterministic clocks and bounded concurrent reservations.</summary>
public sealed partial class GraphExecutionScopeTests
{
    /// <summary>Supplies each optional-resolution scenario independently for every budget dimension.</summary>
    public static TheoryData<GraphBudgetKind, long?, long?, long?, long?> ResolutionCases { get; } =
        CreateResolutionCases();

    /// <summary>Supplies exact rational elapsed-time comparisons, including values beyond double precision.</summary>
    public static TheoryData<long, long, long, bool> ElapsedCases { get; } = CreateElapsedCases();

    /// <summary>Captures a real earlier execution failure without constructing a substitute source error.</summary>
    internal static (GraphExecutionScope Execution, GraphBudgetExceededException Failure) CaptureActualBudgetFailure(
        GraphBudgetKind dimension
    )
    {
        var execution = new GraphExecutionScope(
            OptionsFor(dimension, 0),
            timeProvider: new ManualTimeProvider(),
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        try
        {
            switch (dimension)
            {
                case GraphBudgetKind.ElapsedTime:
                    execution.Checkpoint();

                    break;

                case GraphBudgetKind.ExaminedTransitions:
                    execution.AcquireTransition();

                    break;

                case GraphBudgetKind.RetainedSearchStates:
                    execution.Retain(1);

                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(dimension));
            }
        }
        catch (GraphBudgetExceededException failure) when (failure.Budget == dimension)
        {
            return (execution, failure);
        }

        throw new InvalidOperationException("The earlier zero-budget execution unexpectedly acquired capacity.");
    }

    /// <summary>Builds explicit arithmetic expectations independently of the resolver implementation.</summary>
    private static TheoryData<GraphBudgetKind, long?, long?, long?, long?> CreateResolutionCases()
    {
        var dimensions = new[]
        {
            GraphBudgetKind.ElapsedTime, GraphBudgetKind.ExaminedTransitions, GraphBudgetKind.RetainedSearchStates,
        };

        var inputs = new (long? Call, long? Default, long? Cap, long? Expected)[]
        {
            (null, null, null, null),
            (null, 10, null, 10),
            (4, 10, null, 4),
            (20, 10, 15, 15),
            (2, 10, 15, 2),
            (null, 10, 15, 10),
            (null, 20, 15, 15),
            (null, null, 15, 15),
            (null, 0, 15, 0),
            (null, 20, 0, 0),
            (0, 20, 15, 0),
            (long.MaxValue, null, long.MaxValue, long.MaxValue),
        };

        var result = new TheoryData<GraphBudgetKind, long?, long?, long?, long?>();

        foreach (var dimension in dimensions)
        {
            foreach (var input in inputs)
            {
                result.Add(dimension, input.Call, input.Default, input.Cap, input.Expected);
            }
        }

        return result;
    }

    /// <summary>Specifies rational boundaries directly, including the first integer lost by double.</summary>
    private static TheoryData<long, long, long, bool> CreateElapsedCases() => new()
    {
        { TimeSpan.TicksPerSecond, 0, 0, true },
        { TimeSpan.TicksPerSecond, 9, 10, false },
        { TimeSpan.TicksPerSecond, 10, 10, true },
        { TimeSpan.TicksPerSecond, 11, 10, true },
        { 3, 1, 3_333_333, true },
        { 3, 1, 3_333_334, false },
        { 20_000_000, 1, 1, false },
        { 20_000_000, 2, 1, true },
        { TimeSpan.TicksPerSecond, 9_007_199_254_740_992, 9_007_199_254_740_993, false },
        { TimeSpan.TicksPerSecond, 9_007_199_254_740_993, 9_007_199_254_740_993, true },
        { TimeSpan.TicksPerSecond, long.MaxValue - 1, long.MaxValue, false },
        { TimeSpan.TicksPerSecond, long.MaxValue, long.MaxValue, true },
        { long.MaxValue, long.MaxValue - 1, TimeSpan.TicksPerSecond, false },
        { long.MaxValue, long.MaxValue, TimeSpan.TicksPerSecond, true },
        { long.MaxValue, long.MaxValue, long.MaxValue, false },
        { 1, long.MaxValue, long.MaxValue, true },
    };

    /// <summary>Creates one selected dimension without configuring unrelated limits.</summary>
    private static GraphQueryOptions OptionsFor(
        GraphBudgetKind dimension,
        long? value
    ) => dimension switch
    {
        GraphBudgetKind.ElapsedTime => new GraphQueryOptions
        {
            MaxElapsedTime = value is { } ticks
                ? TimeSpan.FromTicks(ticks)
                : null,
        },
        GraphBudgetKind.ExaminedTransitions => new GraphQueryOptions { MaxExaminedTransitions = value },
        GraphBudgetKind.RetainedSearchStates => new GraphQueryOptions { MaxRetainedSearchStates = value },
        _ => throw new ArgumentOutOfRangeException(nameof(dimension)),
    };

    /// <summary>Observes one dimension in integral units for shared configuration scenarios.</summary>
    private static long? ReadLimit(
        GraphQueryOptions options,
        GraphBudgetKind dimension
    ) => dimension switch
    {
        GraphBudgetKind.ElapsedTime => options.MaxElapsedTime?.Ticks,
        GraphBudgetKind.ExaminedTransitions => options.MaxExaminedTransitions,
        GraphBudgetKind.RetainedSearchStates => options.MaxRetainedSearchStates,
        _ => throw new ArgumentOutOfRangeException(nameof(dimension)),
    };

    /// <summary>Names the public invalid configuration field independently of the error message.</summary>
    private static string ParameterFor(
        GraphBudgetKind dimension
    ) => dimension switch
    {
        GraphBudgetKind.ElapsedTime => nameof(GraphQueryOptions.MaxElapsedTime),
        GraphBudgetKind.ExaminedTransitions => nameof(GraphQueryOptions.MaxExaminedTransitions),
        GraphBudgetKind.RetainedSearchStates => nameof(GraphQueryOptions.MaxRetainedSearchStates),
        _ => throw new ArgumentOutOfRangeException(nameof(dimension)),
    };

    /// <summary>Represents repeated attempts from distinct algorithm stages without resetting their scope.</summary>
    private static void Examine(
        GraphExecutionScope scope,
        int count
    )
    {
        for (var index = 0; index < count; index++)
        {
            scope.AcquireTransition();
        }
    }

    /// <summary>Captures only the intended bounded stop; unexpected concurrent errors still fail the test.</summary>
    private static bool TryAcquireOne(
        GraphExecutionScope scope,
        GraphBudgetKind dimension
    )
    {
        try
        {
            if (dimension is GraphBudgetKind.ExaminedTransitions)
            {
                scope.AcquireTransition();
            }
            else
            {
                scope.Retain(1);
            }

            return true;
        }
        catch (GraphBudgetExceededException error) when (error.Budget == dimension)
        {
            return false;
        }
    }

    /// <summary>Provides deterministic monotonic units without reading a domain clock or sleeping.</summary>
    private sealed class ManualTimeProvider : TimeProvider
    {
        // WHY: The field keyword would drop readonly; a get-only class property gets a mutable backing field.
        // ReSharper disable once ReplaceWithFieldKeyword
        private readonly long _frequency;
        private int _frequencyReads;
        private long _timestamp;
        private int _timestampReads;

        internal ManualTimeProvider(
            long frequency = TimeSpan.TicksPerSecond,
            long timestamp = 0
        )
        {
            _frequency = frequency;
            _timestamp = timestamp;
        }

        internal int FrequencyReads => Volatile.Read(ref _frequencyReads);

        internal int TimestampReads => Volatile.Read(ref _timestampReads);

        public override long TimestampFrequency
        {
            get
            {
                Interlocked.Increment(ref _frequencyReads);

                return _frequency;
            }
        }

        public override long GetTimestamp()
        {
            Interlocked.Increment(ref _timestampReads);

            return Volatile.Read(ref _timestamp);
        }

        public override DateTimeOffset GetUtcNow() => throw new InvalidOperationException(
            "Execution timing must not read a domain clock.");

        internal void Advance(
            long units
        ) => Interlocked.Add(ref _timestamp, units);

        internal void SetTimestamp(
            long timestamp
        ) => Interlocked.Exchange(ref _timestamp, timestamp);
    }

    /// <summary>Makes any unnecessary clock interaction fail deterministically.</summary>
    private sealed class ForbiddenTimeProvider : TimeProvider
    {
        public override long TimestampFrequency => throw new InvalidOperationException("No clock was requested.");

        public override long GetTimestamp() => throw new InvalidOperationException("No clock was requested.");
    }
}
