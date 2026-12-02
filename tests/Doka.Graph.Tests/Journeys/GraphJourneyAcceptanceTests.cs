namespace Doka.Graph.Tests;

/// <summary>Exercises accepted core Journey contracts through terminals and independent literal answers.</summary>
public sealed partial class GraphJourneyAcceptanceTests
{
    private const long Origin = 1000;

    // WHY: Observe real ownership and work without adding an elapsed-time limit or a planning horizon.
    private static readonly GraphQueryOptions s_observed = new()
    {
        MaxExaminedTransitions = long.MaxValue,
        MaxRetainedSearchStates = long.MaxValue,
    };

    private static readonly string[] s_literalIds =
    [
        "GA-011P", "GA-011N", "GA-015P", "GA-015N", "GA-022P", "GA-022N", "GA-024P", "GA-024N",
        "GA-028P", "GA-030P", "GA-054P", "GA-059P", "GA-066P", "GA-067P", "GA-075P", "GA-091P",
        "GA-091N", "GA-092P", "GA-092N", "GA-112P", "GA-112N", "GA-115P", "GA-119P", "GA-119N",
        "GA-121P", "GA-121N", "GA-124P", "GA-124N", "GX-FASTEST", "GX-STARTONLY", "GX-CONTINUOUS-GAP",
        "GX-ZERO-AT-END", "GX-TICK-ONCE", "GX-FASTEST-TIE", "GX-JOURNEY-FINALTIE", "GX-WAIT-STOP-FAIL",
        "GX-WAIT-TOTAL-EQ", "GX-WAIT-VISIT", "GX-WAIT-TOTAL-NORESET", "GX-DEPART-DEADLINE-FAIL",
        "GX-ARRIVAL-DEADLINE-FAIL", "GX-JOURNEY-HOP-DOM", "GX-NONFIFO-NOWAIT",
    ];

    private readonly ITestOutputHelper _output;

    /// <summary>Receives the current test's diagnostic output for accepted contract identifiers.</summary>
    public GraphJourneyAcceptanceTests(
        ITestOutputHelper output
    )
    {
        _output = output;
    }
}
