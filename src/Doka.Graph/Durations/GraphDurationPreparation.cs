namespace Doka.Graph;

/// <summary>Validates raw sections and creates an owned, sorted, nonoverlapping operational normal form.</summary>
internal static class GraphDurationPreparation
{
    /// <summary>Interprets stored fields once without retaining the caller's mutable section buffer.</summary>
    internal static GraphPreparedDurationSection[] Prepare(
        ReadOnlySpan<GraphDurationSection> sections,
        GraphTimePolicy policy
    )
    {
        if (sections.IsEmpty)
        {
            return [];
        }

        var prepared = new GraphPreparedDurationSection[sections.Length];
        var count = 0;

        // WHY: Validate each raw section before omitting empty domains and appending executable sections.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < sections.Length; index++)
        {
            var raw = sections[index]
                ?? throw new GraphDurationException(GraphDurationFailureReason.InvalidSection);

            var function = GraphDurationTemplatePreparation.Interpret(raw, policy, out var window);

            if (raw is GraphDurationSection.Constant constant)
            {
                // WHY: Ordinary preparation validates constants even when their executable domain is empty.
                GraphDurationArithmetic.ConstantTicks(constant.Duration);
            }

            var range = GraphTickRange.FromWindow(window);

            // WHY: A formally positive domain such as (-infinity, MinValue) has no DateTime departure.
            // Validate its original data first, then omit only its empty executable representation.
            if (range.IsEmpty)
            {
                continue;
            }

            var minimumAt = function.ChangeTicks < 0
                ? range.EndExclusive - 1
                : range.StartInclusive;

            if (GraphDurationArithmetic.RawNumerator(in function, minimumAt) < 0)
            {
                throw new GraphDurationException(GraphDurationFailureReason.NegativeDuration);
            }

            prepared[count++] = new GraphPreparedDurationSection(window, range, function);
        }

        Array.Sort(prepared, 0, count, SectionComparer.Instance);
        var canonicalCount = 0;

        // WHY: Only the populated prefix is input; canonicalization rewrites slots already read.
        for (var index = 0; index < count; index++)
        {
            Append(prepared, ref canonicalCount, in prepared[index]);
        }

        if (canonicalCount != prepared.Length)
        {
            Array.Resize(ref prepared, canonicalCount);
        }

        return prepared;
    }

    /// <summary>Combines equal raw functions and handles the discrete single-tick redundancy case exactly.</summary>
    private static void Append(
        GraphPreparedDurationSection[] sections,
        ref int count,
        in GraphPreparedDurationSection next
    )
    {
        if (count == 0)
        {
            sections[count++] = next;

            return;
        }

        var previous = sections[count - 1];

        if (next.Range.StartInclusive > previous.Range.EndExclusive)
        {
            sections[count++] = next;

            return;
        }

        if (previous.Function == next.Function)
        {
            var start = EarlierStart(previous.Window.Start, next.Window.Start);
            var end = LaterEnd(previous.Window.End, next.Window.End);
            var range = new GraphTickRange(
                previous.Range.StartInclusive,
                Math.Max(previous.Range.EndExclusive, next.Range.EndExclusive));

            sections[count - 1] = new GraphPreparedDurationSection(
                new GraphTimeWindow(start, end),
                range,
                previous.Function);

            return;
        }

        if (next.Range.StartInclusive == previous.Range.EndExclusive)
        {
            sections[count++] = next;

            return;
        }

        var overlapEnd = Math.Min(previous.Range.EndExclusive, next.Range.EndExclusive);

        // WHY: Two affine functions agreeing at two distinct ticks are the same function. On one
        // shared tick only their exact raw values matter; equal rounded durations alone are insufficient.
        if (overlapEnd - next.Range.StartInclusive != 1
            || !GraphDurationArithmetic.EqualAt(
                in previous.Function,
                in next.Function,
                next.Range.StartInclusive))
        {
            throw new GraphDurationException(GraphDurationFailureReason.ConflictingSections);
        }

        if (next.Range.EndExclusive <= previous.Range.EndExclusive)
        {
            return;
        }

        if (next.Range.StartInclusive == previous.Range.StartInclusive)
        {
            sections[count - 1] = next;

            return;
        }

        var trimmed = new GraphTimeWindow(
            previous.Window.Start,
            new DateTime(next.Range.StartInclusive, DateTimeKind.Utc));

        sections[count - 1] = new GraphPreparedDurationSection(
            trimmed,
            new GraphTickRange(previous.Range.StartInclusive, next.Range.StartInclusive),
            previous.Function);

        sections[count++] = next;
    }

    /// <summary>Preserves a genuine negative-infinite bound while merging equivalent operational functions.</summary>
    private static DateTime? EarlierStart(
        DateTime? left,
        DateTime? right
    ) => (left, right) switch
    {
        (null, _) or (_, null) => null,
        ({ } first, { } second) => first <= second
            ? first
            : second,
    };

    /// <summary>Preserves a genuine positive-infinite bound while merging equivalent operational functions.</summary>
    private static DateTime? LaterEnd(
        DateTime? left,
        DateTime? right
    ) => (left, right) switch
    {
        (null, _) or (_, null) => null,
        ({ } first, { } second) => first >= second
            ? first
            : second,
    };

    /// <summary>Orders the owned buffer once; longer equal-start sections precede their nested redundancies.</summary>
    private sealed class SectionComparer : IComparer<GraphPreparedDurationSection>
    {
        internal static SectionComparer Instance { get; } = new();

        /// <inheritdoc />
        public int Compare(
            GraphPreparedDurationSection left,
            GraphPreparedDurationSection right
        )
        {
            var start = left.Range.StartInclusive.CompareTo(right.Range.StartInclusive);

            return start != 0
                ? start
                : right.Range.EndExclusive.CompareTo(left.Range.EndExclusive);
        }
    }
}
