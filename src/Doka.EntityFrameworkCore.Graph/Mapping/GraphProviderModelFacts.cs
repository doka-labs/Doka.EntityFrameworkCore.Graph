namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns the qualified native facts; it contains neither services nor operation state.</summary>
internal sealed class GraphProviderModelFacts
{
    internal GraphProviderModelFacts(
        string providerName,
        GraphTimePrecision timePrecision,
        IReadOnlyList<GraphNativePropertyFacts> properties,
        IReadOnlyList<GraphNativeIndexFacts> indexes,
        GraphNativeValueFacts? fixedInstanceKey = null,
        bool requiresAccessPathQualification = false
    )
    {
        ProviderName = providerName;
        TimePrecision = timePrecision;

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        Properties = Array.AsReadOnly(properties.ToArray());

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        Indexes = Array.AsReadOnly(indexes.ToArray());
        FixedInstanceKey = fixedInstanceKey;
        RequiresAccessPathQualification = requiresAccessPathQualification;
    }

    internal string ProviderName { get; }
    internal GraphTimePrecision TimePrecision { get; }
    internal IReadOnlyList<GraphNativePropertyFacts> Properties { get; }
    internal IReadOnlyList<GraphNativeIndexFacts> Indexes { get; }
    internal GraphNativeValueFacts? FixedInstanceKey { get; }
    internal bool RequiresAccessPathQualification { get; }
}
