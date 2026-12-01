namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Separates sufficient exact-value identity from a qualified complete native equality contract.</summary>
internal sealed class GraphReferenceComparison<TKey>
    where TKey : notnull
{
    private readonly Func<TKey, TKey, bool> _exact;

    internal GraphReferenceComparison(
        Func<TKey, TKey, bool> exact,
        IEqualityComparer<TKey>? qualified,
        GraphSupport support
    )
    {
        ArgumentNullException.ThrowIfNull(exact);
        ArgumentNullException.ThrowIfNull(support);

        if (qualified is not null != support.Status is GraphSupportStatus.Supported)
        {
            throw new ArgumentException(
                "A supported full comparison requires its qualified comparer.",
                nameof(support));
        }

        _exact = exact;
        QualifiedComparer = qualified;
        Support = support;
    }

    /// <summary>Gets metadata qualification of arbitrary aliases; exact equal values need no alias proof.</summary>
    internal GraphSupport Support { get; }

    /// <summary>Gets the complete equality/hash contract only when the entire profile is qualified.</summary>
    internal IEqualityComparer<TKey>? QualifiedComparer { get; }

    /// <summary>Recognizes sufficient exact identity without claiming arbitrary native alias equivalence.</summary>
    internal bool IsExactMatch(
        TKey first,
        TKey second
    ) => _exact(first, second);

    /// <summary>Rejects a proven mismatch or an unqualified nonexact comparison without performing IO.</summary>
    internal void RequireCompatible(
        TKey expected,
        TKey actual,
        string parameterName
    )
    {
        if (_exact(expected, actual))
        {
            return;
        }

        if (QualifiedComparer is null)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "The mapping cannot qualify this nonexact graph-instance comparison without database IO.");
        }

        if (!QualifiedComparer.Equals(expected, actual))
        {
            throw new ArgumentException("The reference belongs to another graph instance.", parameterName);
        }
    }
}
