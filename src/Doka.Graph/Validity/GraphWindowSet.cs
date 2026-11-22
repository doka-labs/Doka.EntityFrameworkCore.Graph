namespace Doka.Graph;

/// <summary>Owns the canonical union of one object's half-open UTC availability windows.</summary>
/// <remarks>
/// Windows are sorted, nonempty, disjoint and not directly adjacent. The immutable set owns its
/// storage and is safe for concurrent reads. A missing boundary denotes infinity, not an unknown
/// time or a reserved DateTime value. Definition, object identity and contribution ownership remain
/// responsibilities of the caller's binding; these operations combine time sets on one UTC axis.
/// </remarks>
[PublicAPI]
public sealed class GraphWindowSet
{
    private readonly GraphTimeWindow[] _windows;

    /// <summary>Takes exclusive ownership of an already canonical, exactly sized array.</summary>
    private GraphWindowSet(
        GraphTimeWindow[] windows
    )
    {
        _windows = windows;
    }

    /// <summary>Gets availability containing no time instants, without removing its owning graph object.</summary>
    public static GraphWindowSet Empty { get; } = new([]);

    /// <summary>Gets availability without either a lower or an upper time restriction.</summary>
    public static GraphWindowSet Unbounded { get; } = new([new GraphTimeWindow(null, null)]);

    /// <summary>Gets the number of maximal connected availability windows.</summary>
    public int Count => _windows.Length;

    /// <summary>Gets one canonical window without exposing a mutable backing array.</summary>
    /// <param name="index">The zero-based window index.</param>
    /// <returns>The selected half-open UTC window.</returns>
    /// <exception cref="IndexOutOfRangeException"><paramref name="index" /> is outside this set.</exception>
    public GraphTimeWindow this[
        int index
    ] => _windows[index];

    /// <summary>Gets a read-only view whose storage remains valid for the lifetime of this immutable set.</summary>
    /// <remarks>The span borrows this set's storage; it does not transfer ownership or copy windows.</remarks>
    public ReadOnlySpan<GraphTimeWindow> Windows => _windows;

    /// <summary>Validates and normalizes each input before coalescing overlaps and direct connections.</summary>
    /// <param name="windows">Caller-owned raw windows; null boundaries explicitly mean unbounded sides.</param>
    /// <param name="policy">The shared input and stored-precision policy; omission preserves exact UTC ticks.</param>
    /// <returns>An independently owned canonical set, or <see cref="Empty" /> for an empty input.</returns>
    /// <exception cref="GraphTimeException">An individual input violates the time policy.</exception>
    /// <remarks>
    /// All inputs are validated independently: a valid neighboring window cannot repair an invalid
    /// or precision-collapsed input. No stored-window precision is applied to later membership queries.
    /// </remarks>
    public static GraphWindowSet Create(
        ReadOnlySpan<GraphTimeWindow> windows,
        GraphTimePolicy? policy = null
    )
    {
        if (windows.IsEmpty)
        {
            return Empty;
        }

        var effectivePolicy = policy ?? GraphTimePolicy.Ticks;
        var normalized = new GraphTimeWindow[windows.Length];

        // WHY: Each original must pass its own validation before any coalescing can hide it.
        for (var index = 0; index < windows.Length; index++)
        {
            normalized[index] = effectivePolicy.NormalizeWindow(windows[index]);
        }

        Array.Sort(normalized, WindowComparer.Instance);
        var count = 0;

        // WHY: In-place coalescing never writes beyond the input being read.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < normalized.Length; index++)
        {
            AppendCanonical(normalized, ref count, normalized[index]);
        }

        return TakeCanonical(normalized, count);
    }

    /// <summary>Combines availability without preserving the original contribution segmentation.</summary>
    /// <param name="other">The other canonical set in the caller's qualified object and time context.</param>
    /// <returns>The canonical union; unchanged immutable instances may be shared.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="other" /> is null.</exception>
    public GraphWindowSet Union(
        GraphWindowSet other
    )
    {
        ArgumentNullException.ThrowIfNull(other);

        if (Count == 0)
        {
            return other;
        }

        if (other.Count == 0
            || ReferenceEquals(this, other))
        {
            return this;
        }

        if (ReferenceEquals(this, Unbounded)
            || ReferenceEquals(other, Unbounded))
        {
            return Unbounded;
        }

        var result = new GraphTimeWindow[checked(Count + other.Count)];
        var left = 0;
        var right = 0;
        var count = 0;

        while (left < Count
            || right < other.Count)
        {
            if (right == other.Count
                || (left < Count
                    && CompareStarts(_windows[left].Start, other._windows[right].Start) <= 0))
            {
                AppendCanonical(result, ref count, _windows[left++]);
            }
            else
            {
                AppendCanonical(result, ref count, other._windows[right++]);
            }
        }

        return TakeCanonical(result, count);
    }

    /// <summary>Finds the instants available in both sets without changing either input.</summary>
    /// <param name="other">The other canonical set in the caller's qualified object and time context.</param>
    /// <returns>The canonical intersection, including an ordinary empty result.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="other" /> is null.</exception>
    public GraphWindowSet Intersect(
        GraphWindowSet other
    )
    {
        ArgumentNullException.ThrowIfNull(other);

        if (Count == 0
            || other.Count == 0)
        {
            return Empty;
        }

        if (ReferenceEquals(this, other)
            || ReferenceEquals(other, Unbounded))
        {
            return this;
        }

        if (ReferenceEquals(this, Unbounded))
        {
            return other;
        }

        var result = new GraphTimeWindow[checked(Count + other.Count)];
        var left = 0;
        var right = 0;
        var count = 0;

        while (left < Count
            && right < other.Count)
        {
            var first = _windows[left];
            var second = other._windows[right];
            var start = CompareStarts(first.Start, second.Start) >= 0
                ? first.Start
                : second.Start;

            var end = CompareEnds(first.End, second.End) <= 0
                ? first.End
                : second.End;

            if (start is null
                || end is null
                || start < end)
            {
                AppendCanonical(result, ref count, new GraphTimeWindow(start, end));
            }

            var endOrder = CompareEnds(first.End, second.End);

            if (endOrder <= 0)
            {
                left++;
            }

            if (endOrder >= 0)
            {
                right++;
            }
        }

        return TakeCanonical(result, count);
    }

    /// <summary>Withdraws time coverage, splitting windows when necessary.</summary>
    /// <param name="other">The time set to remove, not an identifier for an original source contribution.</param>
    /// <returns>The remaining canonical coverage; its owning graph object is unaffected.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="other" /> is null.</exception>
    public GraphWindowSet Except(
        GraphWindowSet other
    )
    {
        ArgumentNullException.ThrowIfNull(other);

        if (Count == 0
            || ReferenceEquals(this, other)
            || ReferenceEquals(other, Unbounded))
        {
            return Empty;
        }

        if (other.Count == 0)
        {
            return this;
        }

        // WHY: Each disjoint cut can add at most one fragment beyond the original window count.
        var result = new GraphTimeWindow[checked(Count + other.Count)];
        var count = 0;
        var cutIndex = 0;

        for (var index = 0; index < Count; index++)
        {
            var original = _windows[index];
            var start = original.Start;
            var removedRemainder = false;

            while (cutIndex < other.Count
                && EndsBeforeStart(other._windows[cutIndex].End, start))
            {
                cutIndex++;
            }

            while (cutIndex < other.Count)
            {
                var cut = other._windows[cutIndex];

                if (StartsAfterEnd(cut.Start, original.End))
                {
                    break;
                }

                if (CompareStarts(start, cut.Start) < 0)
                {
                    AppendCanonical(result, ref count, new GraphTimeWindow(start, cut.Start));
                }

                if (CompareEnds(cut.End, original.End) >= 0)
                {
                    // WHY: This same cut may also cover later original windows; retain its index.
                    removedRemainder = true;
                    break;
                }

                start = cut.End;
                cutIndex++;
            }

            if (!removedRemainder)
            {
                AppendCanonical(result, ref count, new GraphTimeWindow(start, original.End));
            }
        }

        return TakeCanonical(result, count);
    }

    /// <summary>Tests a precise UTC instant without reducing its ticks to stored precision.</summary>
    /// <param name="utc">An already interpreted UTC instant.</param>
    /// <returns>Whether the instant lies at or after a start and strictly before its end.</returns>
    /// <exception cref="ArgumentException"><paramref name="utc" /> is not marked UTC.</exception>
    public bool Contains(
        DateTime utc
    )
    {
        RequireUtc(utc, nameof(utc));

        return FindWindow(utc) >= 0;
    }

    /// <summary>Tests departure admission and continuous availability throughout a traversal.</summary>
    /// <param name="departureUtc">The already interpreted UTC departure, which must itself be available.</param>
    /// <param name="arrivalUtc">The UTC arrival; equality with the window's excluded end is permitted.</param>
    /// <returns>Whether departure is admitted and all of [departure, arrival) is available.</returns>
    /// <exception cref="ArgumentException">An instant is not marked UTC.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Arrival precedes departure.</exception>
    /// <remarks>A zero-duration traversal still requires departure membership.</remarks>
    public bool Covers(
        DateTime departureUtc,
        DateTime arrivalUtc
    )
    {
        RequireUtc(departureUtc, nameof(departureUtc));
        RequireUtc(arrivalUtc, nameof(arrivalUtc));

        if (arrivalUtc < departureUtc)
        {
            throw new ArgumentOutOfRangeException(nameof(arrivalUtc), "Arrival must not precede departure.");
        }

        var index = FindWindow(departureUtc);

        return index >= 0
            && (_windows[index].End is not { } end || arrivalUtc <= end);
    }

    /// <summary>Finds one containing window in the sorted, nonoverlapping set.</summary>
    private int FindWindow(
        DateTime utc
    )
    {
        var low = 0;
        var high = Count - 1;

        while (low <= high)
        {
            var middle = low + (high - low) / 2;
            var window = _windows[middle];

            if (window.Start is { } start
                && utc < start)
            {
                high = middle - 1;
            }
            else if (window.End is { } end
                && utc >= end)
            {
                low = middle + 1;
            }
            else
            {
                return middle;
            }
        }

        return -1;
    }

    /// <summary>Appends in start order, merging overlap or exact contact without any tolerance.</summary>
    private static void AppendCanonical(
        GraphTimeWindow[] destination,
        ref int count,
        GraphTimeWindow window
    )
    {
        if (count > 0)
        {
            var previous = destination[count - 1];

            if (previous.End is null
                || window.Start is null
                || window.Start <= previous.End)
            {
                var end = CompareEnds(previous.End, window.End) >= 0
                    ? previous.End
                    : window.End;

                destination[count - 1] = new GraphTimeWindow(previous.Start, end);

                return;
            }
        }

        destination[count++] = window;
    }

    /// <summary>Transfers an owned canonical result while releasing unused retained capacity.</summary>
    private static GraphWindowSet TakeCanonical(
        GraphTimeWindow[] windows,
        int count
    )
    {
        if (count == 0)
        {
            return Empty;
        }

        if (count == 1
            && windows[0].Start is null
            && windows[0].End is null)
        {
            return Unbounded;
        }

        // WHY: A large raw input may coalesce to one window; the immutable result must not retain
        // the original scratch capacity merely because its public view exposes a shorter slice.
        if (windows.Length != count)
        {
            Array.Resize(ref windows, count);
        }

        return new GraphWindowSet(windows);
    }

    /// <summary>Compares lower bounds, interpreting null exclusively as negative infinity.</summary>
    private static int CompareStarts(
        DateTime? left,
        DateTime? right
    ) => left switch
    {
        null => right is null
            ? 0
            : -1,
        { } leftValue => right is { } rightValue
            ? leftValue.CompareTo(rightValue)
            : 1,
    };

    /// <summary>Compares upper bounds, interpreting null exclusively as positive infinity.</summary>
    private static int CompareEnds(
        DateTime? left,
        DateTime? right
    ) => left switch
    {
        null => right is null
            ? 0
            : 1,
        { } leftValue => right is { } rightValue
            ? leftValue.CompareTo(rightValue)
            : -1,
    };

    /// <summary>Reports an excluded end that lies at or before a finite inclusive start.</summary>
    private static bool EndsBeforeStart(
        DateTime? end,
        DateTime? start
    ) => end is { } endValue && start is { } startValue && endValue <= startValue;

    /// <summary>Reports a finite start that lies at or after a finite excluded end.</summary>
    private static bool StartsAfterEnd(
        DateTime? start,
        DateTime? end
    ) => start is { } startValue && end is { } endValue && startValue >= endValue;

    /// <summary>Keeps domain evaluation distinct from the mapping's external input conversion.</summary>
    private static void RequireUtc(
        DateTime value,
        string parameterName
    )
    {
        if (value.Kind is not DateTimeKind.Utc)
        {
            throw new ArgumentException("The evaluation instant must already be UTC.", parameterName);
        }
    }

    /// <summary>Provides one reusable lower-bound order for raw-window normalization.</summary>
    private sealed class WindowComparer : IComparer<GraphTimeWindow>
    {
        internal static WindowComparer Instance { get; } = new();

        public int Compare(
            GraphTimeWindow left,
            GraphTimeWindow right
        )
        {
            var startOrder = CompareStarts(left.Start, right.Start);

            return startOrder is not 0
                ? startOrder
                : CompareEnds(left.End, right.End);
        }
    }
}
