namespace Doka.Graph;

/// <summary>Supplies ordered extended ranges after proved Count and original-start selection.</summary>
internal interface IGraphRecurrenceRangeSource : IDisposable
{
    /// <summary>Gets whether another source range exists; proving EOF constructs no projection record.</summary>
    bool HasNext { get; }

    /// <summary>Proves availability while observing cancellation inside potentially long source expansion.</summary>
    /// <remarks>Constant-time sources use this default; expanding sources propagate the token internally.</remarks>
    bool HasNextFor(
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        return HasNext;
    }

    /// <summary>Constructs the next complete source record only after its consumer reserves ownership.</summary>
    GraphRecurrenceSegment ReadNext();

    /// <summary>Constructs the reserved record while observing cancellation in any required expansion.</summary>
    GraphRecurrenceSegment ReadNextFor(
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        return ReadNext();
    }

    /// <summary>Skips ranges whose ends cannot survive an already proved excluded prefix.</summary>
    /// <remarks>A source may retain its position when it lacks a stronger safe skip proof.</remarks>
    void SkipBefore(
        long endExclusive
    );

    /// <summary>Skips an excluded prefix while observing cancellation in any required source work.</summary>
    void SkipBeforeFor(
        long endExclusive,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        SkipBefore(endExclusive);
    }
}
