namespace Doka.Graph.Providers.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class ProviderGraph : GraphAccess<long, long, long>
{
    internal static GraphData<ProviderNodeData> NodeData { get; } = new("providers.node-data");
    internal static GraphData<ProviderEdgeData> EdgeData { get; } = new("providers.edge-data");
    internal static GraphCosts<long> Cost { get; } = GraphCosts.Int64("providers.cost");
    internal static GraphCosts<decimal> Fare { get; } = GraphCosts.Decimal("providers.fare");
    internal static GraphSignedCosts<long> Balance { get; } = GraphCosts.SignedInt64("providers.balance");
    internal static GraphDurations Fixed { get; } = new("providers.fixed");
    internal static GraphDurations Profile { get; } = new("providers.profile");
}
