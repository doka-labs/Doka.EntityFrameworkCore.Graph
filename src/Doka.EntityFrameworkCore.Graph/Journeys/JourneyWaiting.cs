namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes explicit intermediate waiting with independently optional inclusive limits.</summary>
[PublicAPI]
public sealed class JourneyWaiting
{
    private JourneyWaiting(
        GraphJourneyWaitMode mode,
        TimeSpan? maximumPerStop,
        TimeSpan? maximumTotal
    )
    {
        Mode = mode;
        MaximumPerStop = maximumPerStop;
        MaximumTotal = maximumTotal;
    }

    /// <summary>Gets the policy requiring departure at every intermediate arrival.</summary>
    public static JourneyWaiting Forbidden { get; } = new(GraphJourneyWaitMode.Forbidden, null, null);

    internal GraphJourneyWaitMode Mode { get; }
    internal TimeSpan? MaximumPerStop { get; }
    internal TimeSpan? MaximumTotal { get; }

    /// <summary>Allows waiting subject to every independently supplied inclusive limit.</summary>
    /// <param name="maximumPerStop">An optional per-visit limit; null imposes no request limit.</param>
    /// <param name="maximumTotal">An independent optional cumulative limit.</param>
    /// <returns>An immutable waiting policy with no implicit numeric limits.</returns>
    public static JourneyWaiting Allow(
        TimeSpan? maximumPerStop,
        TimeSpan? maximumTotal
    )
    {
        _ = new GraphJourneyRequest(
            DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc),
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.Existence,
            maximumPerStop,
            maximumTotal);

        return new JourneyWaiting(GraphJourneyWaitMode.Allowed, maximumPerStop, maximumTotal);
    }
}
