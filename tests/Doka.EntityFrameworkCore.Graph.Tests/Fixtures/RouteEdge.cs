namespace Doka.EntityFrameworkCore.Graph.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class RouteEdge
{
    public Guid GraphId { get; set; }
    public Guid Id { get; set; }
    public Guid FromId { get; set; }
    public Guid ToId { get; set; }
    public long Fare { get; set; }
    public decimal Balance { get; set; }
    public TimeSpan FixedDuration { get; set; }
    public GraphEdgeAvailabilityRule AvailabilityRule { get; set; }
    public bool CalendarEnabled { get; set; }
    public string CalendarZone { get; set; } = string.Empty;
    public DayOfWeek CalendarDay { get; set; }
    public DateTime CalendarAnchorUtc { get; set; }
    public TimeSpan LocalOpen { get; set; }
    public TimeSpan LocalClose { get; set; }
}
