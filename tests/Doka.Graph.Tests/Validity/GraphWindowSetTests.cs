namespace Doka.Graph.Tests;

/// <summary>Checks interval algebra against direct time-membership oracles and explicit boundary cases.</summary>
public sealed partial class GraphWindowSetTests
{
    private static readonly DateTime s_originUtc = new(
        2026,
        1,
        1,
        0,
        0,
        0,
        DateTimeKind.Utc);

    private static readonly GraphTimeWindow[] s_inputWindows = CreateInputWindows();

    /// <summary>Gets every pair of valid small windows, including either unbounded side.</summary>
    public static TheoryData<int, int> RawWindowPairs { get; } = CreateRawWindowPairs();

    /// <summary>Gets every pair of four-tick availability masks.</summary>
    public static TheoryData<int, int> MaskPairs { get; } = CreateMaskPairs();

    /// <summary>Gets every ordered departure/arrival pair for every four-tick availability mask.</summary>
    public static TheoryData<int, int, int> CoverageCases { get; } = CreateCoverageCases();

    /// <summary>Builds valid raw intervals independently of canonicalization.</summary>
    private static GraphTimeWindow[] CreateInputWindows()
    {
        List<GraphTimeWindow> result = [new(null, null)];

        for (var tick = -2; tick <= 2; tick++)
        {
            result.Add(new GraphTimeWindow(null, At(tick)));
            result.Add(new GraphTimeWindow(At(tick), null));
        }

        for (var start = -2; start < 2; start++)
        {
            for (var end = start + 1; end <= 2; end++)
            {
                result.Add(Window(start, end));
            }
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return result.ToArray();
    }

    /// <summary>Exposes individually discoverable primitive theory arguments.</summary>
    private static TheoryData<int, int> CreateRawWindowPairs()
    {
        var result = new TheoryData<int, int>();

        for (var first = 0; first < s_inputWindows.Length; first++)
        {
            for (var second = 0; second < s_inputWindows.Length; second++)
            {
                result.Add(first, second);
            }
        }

        return result;
    }

    /// <summary>Enumerates all pairs of independent four-bit time-membership sets.</summary>
    private static TheoryData<int, int> CreateMaskPairs()
    {
        var result = new TheoryData<int, int>();

        for (var first = 0; first < 16; first++)
        {
            for (var second = 0; second < 16; second++)
            {
                result.Add(first, second);
            }
        }

        return result;
    }

    /// <summary>Enumerates bounded departure/arrival pairs without depending on interval algorithms.</summary>
    private static TheoryData<int, int, int> CreateCoverageCases()
    {
        var result = new TheoryData<int, int, int>();

        for (var mask = 0; mask < 16; mask++)
        {
            for (var departure = -1; departure <= 4; departure++)
            {
                for (var arrival = departure; arrival <= 5; arrival++)
                {
                    result.Add(mask, departure, arrival);
                }
            }
        }

        return result;
    }

    /// <summary>Produces source unit windows from an independent bit-set fixture.</summary>
    private static GraphWindowSet FromMask(
        int mask
    )
    {
        List<GraphTimeWindow> input = [];

        for (var tick = 0; tick < 4; tick++)
        {
            if ((mask & (1 << tick)) is not 0)
            {
                input.Add(Window(tick, tick + 1));
            }
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return GraphWindowSet.Create(input.ToArray());
    }

    /// <summary>Evaluates raw-window membership directly, without sorting, merging or set operations.</summary>
    private static bool[] RawMembership(
        ReadOnlySpan<GraphTimeWindow> input
    )
    {
        var result = new bool[8];

        for (var offset = 0; offset < result.Length; offset++)
        {
            var instant = At(offset - 3);

            foreach (var window in input)
            {
                if (RawContains(window, instant))
                {
                    result[offset] = true;
                    break;
                }
            }
        }

        return result;
    }

    /// <summary>Applies Boolean operations directly to the raw interval membership predicates.</summary>
    private static bool[] RawBinaryMembership(
        GraphTimeWindow first,
        GraphTimeWindow second,
        int operation
    )
    {
        var result = new bool[8];

        for (var offset = 0; offset < result.Length; offset++)
        {
            var instant = At(offset - 3);
            var left = RawContains(first, instant);
            var right = RawContains(second, instant);
            result[offset] = operation switch
            {
                0 => left || right,
                1 => left && right,
                _ => left && !right,
            };
        }

        return result;
    }

    /// <summary>States half-open membership independently of canonical ordering or production helpers.</summary>
    private static bool RawContains(
        GraphTimeWindow window,
        DateTime instant
    ) => (window.Start is null || window.Start <= instant)
        && (window.End is null || instant < window.End);

    /// <summary>Evaluates the expected membership directly from a bit mask.</summary>
    private static bool[] MaskMembership(
        int mask
    )
    {
        var result = new bool[8];

        for (var offset = 0; offset < result.Length; offset++)
        {
            var tick = offset - 3;
            result[offset] = tick is >= 0 and < 4 && (mask & (1 << tick)) is not 0;
        }

        return result;
    }

    /// <summary>Reads precisely the oracle's bounded observation domain from an actual result.</summary>
    private static bool[] ObserveMembership(
        GraphWindowSet set
    )
    {
        var result = new bool[8];

        for (var offset = 0; offset < result.Length; offset++)
        {
            result[offset] = set.Contains(At(offset - 3));
        }

        return result;
    }

    /// <summary>Independently enumerates admitted departure and every required discrete tick.</summary>
    private static bool ExpectedCoverage(
        int mask,
        int departure,
        int arrival
    )
    {
        if (departure < 0
            || departure >= 4
            || (mask & (1 << departure)) is 0)
        {
            return false;
        }

        for (var tick = departure; tick < arrival; tick++)
        {
            if (tick >= 4
                || (mask & (1 << tick)) is 0)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks observable canonical representation in addition to time-membership equivalence.</summary>
    private static void AssertCanonical(
        GraphWindowSet set
    )
    {
        for (var index = 0; index < set.Count; index++)
        {
            var window = set[index];
            Assert.True(window.Start is null || window.Start.Value.Kind is DateTimeKind.Utc);
            Assert.True(window.End is null || window.End.Value.Kind is DateTimeKind.Utc);
            Assert.True(window.Start is null || window.End is null || window.Start < window.End);

            if (index > 0)
            {
                Assert.True(
                    set[index - 1].End is { } previousEnd
                    && window.Start is { } nextStart
                    && previousEnd < nextStart);
            }
        }
    }

    /// <summary>Creates finite fixture windows on the exact test tick axis.</summary>
    private static GraphTimeWindow Window(
        int start,
        int end
    ) => new(At(start), At(end));

    /// <summary>Maps a small relative tick to a fixed UTC instant without using the system clock.</summary>
    private static DateTime At(
        int tick
    ) => s_originUtc.AddTicks(tick);
}
