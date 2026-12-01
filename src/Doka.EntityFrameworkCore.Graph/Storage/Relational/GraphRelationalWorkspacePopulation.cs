namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies the exact existing owned population changed by one append or complete drain.</summary>
internal readonly record struct GraphRelationalWorkspacePopulation(
    string Address,
    string Predicate,
    long MaximumAffected,
    long? ExpectedBefore,
    bool Appends
);
