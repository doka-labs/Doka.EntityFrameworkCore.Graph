namespace Doka.Graph;

public sealed partial class GraphWindowSet
{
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
                AppendCanonical(result, ref count, original with { Start = start });
            }
        }

        return TakeCanonical(result, count);
    }
}
