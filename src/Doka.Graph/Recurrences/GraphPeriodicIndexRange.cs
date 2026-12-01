namespace Doka.Graph;

/// <summary>Separates a finite selected index interval from a genuinely unlimited upper index.</summary>
internal readonly record struct GraphPeriodicIndexRange(
    Int128 First,
    Int128? Last
)
{
    internal bool IsEmpty => Last is { } last && First > last;
}
