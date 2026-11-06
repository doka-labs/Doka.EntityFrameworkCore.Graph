namespace Doka.Graph;

/// <summary>Owns one canonical duration function and its normalized raw and finite operational domains.</summary>
internal readonly struct GraphPreparedDurationSection
{
    private readonly bool _unboundedStart;

    /// <summary>Constructs one owned prepared value after its raw domain and function have been validated.</summary>
    internal GraphPreparedDurationSection(
        GraphTimeWindow window,
        GraphTickRange range,
        GraphDurationFunction function
    )
    {
        // WHY: Only negative infinity and finite MinValue share a clipped start. A finite raw end
        // never reaches M+1, so that operational endpoint already identifies an unbounded end.
        _unboundedStart = window.Start is null;
        Range = range;
        Function = function;
    }

    /// <summary>Reconstructs the effective domain without storing a duplicate nullable DateTime pair.</summary>
    internal GraphTimeWindow Window => new(
        _unboundedStart
            ? null
            : new DateTime(Range.StartInclusive, DateTimeKind.Utc),
        Range.EndExclusive == GraphTickRange.MaximumExclusive
            ? null
            : new DateTime(Range.EndExclusive, DateTimeKind.Utc));

    /// <summary>Gets the finite operational domain on the DateTime tick axis.</summary>
    internal readonly GraphTickRange Range;

    /// <summary>Stores the canonical function as a field so evaluators can borrow it without a property copy.</summary>
    internal readonly GraphDurationFunction Function;
}
