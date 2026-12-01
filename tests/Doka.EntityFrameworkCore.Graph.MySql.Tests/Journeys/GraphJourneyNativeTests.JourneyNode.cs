namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphJourneyNativeTests
{
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class JourneyNode
    {
        public long GraphId { get; set; }
        public int Id { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
        public long TransferTicks { get; set; }
        public long? MaximumTicks { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class JourneyEdge
    {
        public long GraphId { get; set; }
        public int Id { get; set; }
        public int From { get; set; }
        public int To { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
        public long DurationTicks { get; set; }
        public GraphEdgeAvailabilityRule Rule { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class JourneyOtherEdge
    {
        public long GraphId { get; set; }
        public int Id { get; set; }
        public int From { get; set; }
        public int To { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
        public bool Enabled { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class JourneySection
    {
        public int Id { get; set; }
        public long GraphId { get; set; }
        public int Edge { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
        public GraphDurationSectionKind Kind { get; set; }
        public TimeSpan Base { get; set; }
        public DateTime Origin { get; set; }
        public long Change { get; set; }
        public long Elapsed { get; set; }
    }
}
