namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Qualifies pure reference addresses independently of model conventions and query execution.</summary>
/// <remarks>
/// Services retain model facts or weakly keyed nonsecret configuration projections.
/// Execution authority remains operation-owned.
/// </remarks>
internal abstract class GraphReferenceProvider
{
    private static readonly ConditionalWeakTable<GraphModelDescriptor, ExactComparison> s_exactComparisons = new();

    internal abstract string ProviderName { get; }

    /// <summary>Recognizes sufficient exact-value identity without requiring native alias equivalence.</summary>
    internal bool HasExactGraphKeyMatch(
        GraphModelDescriptor descriptor,
        GraphInstanceKey first,
        GraphInstanceKey second
    )
    {
        if (s_exactComparisons.TryGetValue(descriptor, out var comparison))
        {
            return comparison.Matches(first, second);
        }

        return s_exactComparisons
            .GetValue(descriptor, definition => ExactComparison.Create(this, definition))
            .Matches(first, second);
    }

    /// <summary>Reads only the actual selected connection's public configuration, without opening it.</summary>
    internal abstract GraphStoreAddress CaptureAddress(
        DbContext context
    );

    /// <summary>Captures pure comparison qualification without requiring an arbitrary-alias comparer.</summary>
    internal abstract GraphReferenceComparison<TGraphKey> GetGraphReferenceComparison<TGraphKey>(
        GraphModelDescriptor descriptor
    )
        where TGraphKey : notnull;

    /// <summary>Rejects a configured route change without performing database IO.</summary>
    internal abstract void ValidateAddress(
        DbContext context,
        GraphStoreAddress captured
    );

    /// <summary>Checks the leased native route and actual database before dependent graph work.</summary>
    internal abstract void ValidateExecutionAddress(
        GraphStoreAddress captured,
        DbConnection actualConnection,
        string? actualDatabase
    );

    private sealed class ExactComparison
    {
        private readonly Func<GraphInstanceKey, GraphInstanceKey, bool> _matches;

        private ExactComparison(
            Func<GraphInstanceKey, GraphInstanceKey, bool> matches
        )
        {
            _matches = matches;
        }

        internal bool Matches(
            GraphInstanceKey first,
            GraphInstanceKey second
        ) => _matches(first, second);

        internal static ExactComparison Create(
            GraphReferenceProvider provider,
            GraphModelDescriptor descriptor
        )
        {
            var factory = typeof(ExactComparison).GetMethod(
                    nameof(CreateTyped),
                    BindingFlags.NonPublic
                    | BindingFlags.Static)
                ?? throw new InvalidOperationException("The exact-key adapter is absent.");

            var create = factory
                .MakeGenericMethod(descriptor.GraphKeyType)
                .CreateDelegate<Func<GraphReferenceProvider, GraphModelDescriptor, ExactComparison>>();

            // WHY: Only a pure descriptor-qualified comparison is retained. Context, rental,
            // transaction and caller key values never enter this model-lifetime adapter cache.
            return create(provider, descriptor);
        }

        [UsedImplicitly]
        private static ExactComparison CreateTyped<TKey>(
            GraphReferenceProvider provider,
            GraphModelDescriptor descriptor
        )
            where TKey : notnull
        {
            var comparison = provider.GetGraphReferenceComparison<TKey>(descriptor);

            return new ExactComparison((first, second) => comparison.IsExactMatch(
                first.Require<TKey>(),
                second.Require<TKey>()));
        }
    }
}
