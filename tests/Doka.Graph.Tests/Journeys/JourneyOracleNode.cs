namespace Doka.Graph.Tests;

/// <summary>Declares admission, optional availability and visit limits independently of a source.</summary>
internal sealed record JourneyOracleNode(
    string Key,
    IReadOnlyList<JourneyOracleWindow>? Availability = null,
    long? MinimumTransferTicks = null,
    long? MaximumStayTicks = null,
    bool IsAdmitted = true
);
