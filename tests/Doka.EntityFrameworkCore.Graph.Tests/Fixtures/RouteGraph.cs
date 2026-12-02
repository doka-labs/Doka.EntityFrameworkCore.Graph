namespace Doka.EntityFrameworkCore.Graph.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class RouteGraph : GraphAccess<Guid, Guid, Guid>
{
    public static readonly GraphCosts<long> Fare = GraphCosts.Int64("fare");
    public static readonly GraphSignedCosts<decimal> Balance = GraphCosts.SignedDecimal("balance");
    public static readonly GraphCosts<long> Hop = GraphCosts.Int64("hop");
    public static readonly GraphDurations Travel = new("travel");
    public static readonly GraphDurations Constant = new("constant");
    public static readonly GraphDurations Profile = new("profile");
    public static readonly GraphData<ScheduleValues> Schedule = new("schedule");
}
