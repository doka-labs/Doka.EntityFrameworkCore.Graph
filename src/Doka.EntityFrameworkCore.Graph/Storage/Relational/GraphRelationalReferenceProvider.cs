namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Shares reference-family comparison while native providers own configured store addresses.</summary>
internal abstract class GraphRelationalReferenceProvider : GraphReferenceProvider
{
    internal override GraphReferenceComparison<TGraphKey> GetGraphReferenceComparison<TGraphKey>(
        GraphModelDescriptor descriptor
    )
    {
        GraphKeyDescriptor? key = null;

        // WHY: Inspect indexed sources in declaration order, preferring the first explicit Instance key.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < descriptor.Sources.Count; index++)
        {
            var source = descriptor.Sources[index];

            if (source.GraphKey is not { } candidate)
            {
                continue;
            }

            key ??= candidate;

            if (source.Kind is GraphSourceKind.Instance)
            {
                key = candidate;

                break;
            }
        }

        if (key is not null
            && key.CanonicalType == typeof(TGraphKey))
        {
            // WHY: Stored representative equality and explicitly asserted native alias comparison
            // have different evidence. The shared owner preserves that distinction for every adapter.
            return GraphRelationalCanonicalComparer<TGraphKey>.GetReferenceComparison(descriptor, key);
        }

        if (key is null
            && descriptor.FixedInstanceKey is GraphInstanceKey<TGraphKey>)
        {
            var comparer = EqualityComparer<TGraphKey>.Default;

            return new GraphReferenceComparison<TGraphKey>(comparer.Equals, comparer, GraphSupport.Supported);
        }

        throw new GraphMappingException("The graph reference has no qualified complete instance-key binding.");
    }

    internal override void ValidateAddress(
        DbContext context,
        GraphStoreAddress captured
    ) => RequireSameAddress(captured, CaptureAddress(context));

    /// <summary>Checks exact configured-route fields without disclosing any secret connection settings.</summary>
    protected static void RequireSameAddress(
        GraphStoreAddress expected,
        GraphStoreAddress actual
    )
    {
        if (expected != actual)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.SessionChanged,
                "The configured native address differs from the bound graph store.");
        }
    }
}
