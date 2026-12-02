namespace Doka.Graph;

/// <summary>Selects whether a completed intermediate visit may wait before its next traversal.</summary>
[PublicAPI]
public enum GraphJourneyWaitMode
{
    /// <summary>Allow waiting subject to every independently present visit and total constraint.</summary>
    Allowed,

    /// <summary>Require each intermediate departure to equal that visit's arrival.</summary>
    Forbidden,
}
