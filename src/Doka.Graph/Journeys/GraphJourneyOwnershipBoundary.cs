namespace Doka.Graph;

/// <summary>Names synchronous published-owner observations without callbacks or a history registry.</summary>
internal enum GraphJourneyOwnershipBoundary
{
    Published,
    BeforeOutput,
    BeforeCleanup,
}
