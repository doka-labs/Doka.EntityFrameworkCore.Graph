namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Shares one complete graph value and its qualified key comparer without retaining host state.</summary>
internal readonly struct GraphReferenceBinding<TGraphKey>
    where TGraphKey : notnull
{
    private readonly GraphReferenceComparison<TGraphKey> _comparison;

    internal GraphReferenceBinding(
        GraphReferenceDomain domain,
        TGraphKey key,
        GraphReferenceComparison<TGraphKey> comparison
    )
    {
        ArgumentNullException.ThrowIfNull(comparison);
        Reference = new GraphReference<TGraphKey>(domain, key);
        Instance = GraphInstanceKey.Of(key);
        _comparison = comparison;
    }

    internal GraphReference<TGraphKey> Reference { get; }

    /// <summary>Gets the typed native carrier of the same graph-instance key.</summary>
    internal GraphInstanceKey<TGraphKey> Instance { get; }

    /// <summary>Gets metadata support for arbitrary instance aliases without evaluating any key callback.</summary>
    internal GraphSupport ComparisonSupport => _comparison.Support;

    /// <summary>Checks complete semantic compatibility; relative keys never stand for an arbitrary domain.</summary>
    internal void RequireCompatible(
        GraphReference<TGraphKey> actual,
        string parameterName
    )
    {
        RequireDomainCompatible(actual, parameterName);
        _comparison.RequireCompatible(Reference.Key, actual.Key, parameterName);
    }

    /// <summary>Checks description provenance without running converters or comparison callbacks.</summary>
    internal void RequireDomainCompatible(
        GraphReference<TGraphKey> actual,
        string parameterName
    )
    {
        actual.EnsureValid();

        if (actual.Domain is null
            || !Reference.Domain!.Equals(actual.Domain))
        {
            throw new ArgumentException(
                "The reference belongs to another graph definition, store or instance.",
                parameterName);
        }
    }
}
