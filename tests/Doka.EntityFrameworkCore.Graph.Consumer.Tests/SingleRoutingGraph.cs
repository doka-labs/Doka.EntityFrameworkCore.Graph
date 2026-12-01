namespace Doka.Graph.Consumer.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class SingleRoutingGraph : GraphAccess<long, long, long>
{
    internal static GraphDurations Profile { get; } = new("single.fifo");
}
