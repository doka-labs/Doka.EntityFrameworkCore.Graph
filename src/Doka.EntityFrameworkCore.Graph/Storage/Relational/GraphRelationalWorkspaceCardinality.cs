namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Defines one actual owned population whose native cardinality proves an append or complete drain.</summary>
internal readonly record struct GraphRelationalWorkspaceCardinality(
    string CountSql,
    long MaximumAffected,
    long? ExpectedBefore,
    bool Appends
)
{
    /// <summary>Checks tracked population evidence before any large native mutation is dispatched.</summary>
    internal void RequireBefore(
        long actual
    )
    {
        if (MaximumAffected < 0
            || actual < 0
            || (!Appends && actual > MaximumAffected)
            || (ExpectedBefore is { } expected && actual != expected))
        {
            throw ChangedPopulation();
        }
    }

    /// <summary>Retains full Int64 differences and rejects partial drains, reversals or impossible counts.</summary>
    internal long Changed(
        long before,
        long after
    )
    {
        RequireBefore(before);

        if (after < 0
            || (Appends && after < before)
            || (!Appends && after != 0))
        {
            throw ChangedPopulation();
        }

        var changed = Appends
            ? after - before
            : before;

        if (changed > MaximumAffected)
        {
            throw ChangedPopulation();
        }

        return changed;
    }

    private static GraphQueryException ChangedPopulation() => new(
        GraphQueryFailureReason.SessionChanged,
        "The actual native workspace cardinality differs from its owned mutation contract.");
}
