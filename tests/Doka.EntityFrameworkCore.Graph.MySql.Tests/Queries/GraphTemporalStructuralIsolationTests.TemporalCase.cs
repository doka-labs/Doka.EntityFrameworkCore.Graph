namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTemporalStructuralIsolationTests
{
    /// <summary>Holds one arranged graph with or without calendar roles and its explicit structural view.</summary>
    private sealed record TemporalCase(
        bool Calendar,
        NativeDatabase Database,
        NativeContext Context,
        IDbContextTransaction Transaction,
        GraphScope<long, long, long> Ordinary,
        GraphScope<long, long, long> Scope,
        GraphModelDescriptor Descriptor
    );

    /// <summary>Holds the support answers inspected before any structural terminal runs.</summary>
    private sealed record Support(
        GraphSupport ImplicitView,
        GraphSupport Structural,
        GraphSupport Path,
        int CommandsAfterInspection
    );

    private sealed class ActivationObservation : IDisposable
    {
        private readonly ActivationObservation? _previous = s_activation.Value;

        internal ActivationObservation()
        {
            s_activation.Value = this;
        }

        internal int TimeCalls { get; set; }
        internal int CalendarCalls { get; set; }

        public void Dispose() => s_activation.Value = _previous;
    }

    /// <summary>Declares structural identities alongside temporal roles with no temporal query consumer.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TemporalGraph : GraphAccess<long, long, long>
    {
        /// <summary>Identifies the unused per-edge traversal duration.</summary>
        public static readonly GraphDurations Travel = new("travel");

        /// <summary>Identifies the unused affine duration profile.</summary>
        public static readonly GraphDurations Profile = new("profile");
    }

    /// <summary>Stores native duration ticks independently of the graph input-time converter.</summary>
    public sealed class DurationTicksConverter : ValueConverter<TimeSpan, long>
    {
        /// <summary>Creates a reversible stored-value mapping, including deliberately unusable durations.</summary>
        public DurationTicksConverter() : base(value => value.Ticks, value => TimeSpan.FromTicks(value)) { }
    }

    /// <summary>An existing required graph population.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Population : INativeHostEntity
    {
        /// <summary>Records host construction during the observed terminal.</summary>
        public Population()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the graph identity.</summary>
        public long Id { get; set; }
    }

    /// <summary>A node with time-invalid payload independent of its structural membership.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Node : INativeHostEntity
    {
        /// <summary>Records host construction during the observed terminal.</summary>
        public Node()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the canonical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets explicit interval presence.</summary>
        public bool TemporalPresent { get; set; }

        /// <summary>Gets or sets the raw inclusive bound.</summary>
        public DateTime? TemporalFromUtc { get; set; }

        /// <summary>Gets or sets the raw exclusive bound.</summary>
        public DateTime? TemporalUntilUtc { get; set; }

        /// <summary>Gets or sets the unused minimum transfer.</summary>
        public TimeSpan TemporalMinimumTransfer { get; set; }

        /// <summary>Gets or sets the unused waiting bound.</summary>
        public TimeSpan? TemporalMaximumWait { get; set; }
    }

    /// <summary>An authoritative edge whose temporal payload cannot make a structural edge disappear.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Edge : INativeHostEntity
    {
        /// <summary>Records host construction during the observed terminal.</summary>
        public Edge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the independent original identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the source node.</summary>
        public long FromId { get; set; }

        /// <summary>Gets or sets the target node.</summary>
        public long ToId { get; set; }

        /// <summary>Gets or sets the unused journey rule.</summary>
        public GraphEdgeAvailabilityRule TemporalJourneyRule { get; set; }

        /// <summary>Gets or sets the unused traversal duration.</summary>
        public TimeSpan TemporalTravelDuration { get; set; }
    }

    /// <summary>An edge-owned finite window, deliberately reversed in this fixture.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Window : INativeHostEntity
    {
        /// <summary>Records host construction during the observed terminal.</summary>
        public Window()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the generated host locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the owning original edge.</summary>
        public long EdgeId { get; set; }

        /// <summary>Gets or sets the raw inclusive bound.</summary>
        public DateTime? FromUtc { get; set; }

        /// <summary>Gets or sets the raw exclusive bound.</summary>
        public DateTime? UntilUtc { get; set; }
    }

    /// <summary>An affine profile row with a zero denominator that structural execution must never evaluate.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class DurationRow : INativeHostEntity
    {
        /// <summary>Records host construction during the observed terminal.</summary>
        public DurationRow()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the generated host locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the owning original edge.</summary>
        public long EdgeId { get; set; }

        /// <summary>Gets or sets the raw departure start.</summary>
        public DateTime? FromUtc { get; set; }

        /// <summary>Gets or sets the raw departure end.</summary>
        public DateTime? UntilUtc { get; set; }

        /// <summary>Gets or sets the stored section form.</summary>
        public GraphDurationSectionKind Kind { get; set; }

        /// <summary>Gets or sets the raw duration at the origin.</summary>
        public TimeSpan BaseDuration { get; set; }

        /// <summary>Gets or sets the raw linear origin.</summary>
        public DateTime OriginUtc { get; set; }

        /// <summary>Gets or sets the signed rate numerator.</summary>
        public long ChangeTicks { get; set; }

        /// <summary>Gets or sets the deliberately unusable denominator.</summary>
        public long ElapsedTicks { get; set; }
    }

    /// <summary>A structured periodic rule with count and both independent end bounds.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class PeriodicRow : INativeHostEntity
    {
        /// <summary>Records host construction during the observed terminal.</summary>
        public PeriodicRow()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the scoped rule identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the owning original edge.</summary>
        public long EdgeId { get; set; }

        /// <summary>Gets or sets the raw first start.</summary>
        public DateTime? FromUtc { get; set; }

        /// <summary>Gets or sets the raw first end.</summary>
        public DateTime? UntilUtc { get; set; }

        /// <summary>Gets or sets the raw elapsed period.</summary>
        public TimeSpan Period { get; set; }

        /// <summary>Gets or sets the raw valid-occurrence bound.</summary>
        public long? Count { get; set; }

        /// <summary>Gets or sets the raw last original start.</summary>
        public DateTime? LastStartUtc { get; set; }

        /// <summary>Gets or sets the raw contribution end.</summary>
        public DateTime? AvailabilityEndUtc { get; set; }
    }

    /// <summary>An exception owned by a structured periodic rule.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class PeriodicExclusion : INativeHostEntity
    {
        /// <summary>Records host construction during the observed terminal.</summary>
        public PeriodicExclusion()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the generated host locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the owning rule.</summary>
        public long RuleId { get; set; }

        /// <summary>Gets or sets the raw exception start.</summary>
        public DateTime? FromUtc { get; set; }

        /// <summary>Gets or sets the raw exception end.</summary>
        public DateTime? UntilUtc { get; set; }
    }

    /// <summary>A mapped monthly calendar rule with raw window, count and contribution bounds.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CalendarRow : INativeHostEntity
    {
        /// <summary>Records host construction during the observed terminal.</summary>
        public CalendarRow()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the scoped rule identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the owning original edge.</summary>
        public long EdgeId { get; set; }

        /// <summary>Gets or sets the raw month interval.</summary>
        public int Step { get; set; }

        /// <summary>Gets or sets the original requested day.</summary>
        public int Day { get; set; }

        /// <summary>Gets or sets the deliberately unresolvable zone.</summary>
        public string Zone { get; set; } = string.Empty;

        /// <summary>Gets or sets the UTC phase anchor.</summary>
        public DateTime AnchorUtc { get; set; }

        /// <summary>Gets or sets the raw local start boundary.</summary>
        public TimeSpan LocalStart { get; set; }

        /// <summary>Gets or sets the raw local end boundary.</summary>
        public TimeSpan LocalEnd { get; set; }

        /// <summary>Gets or sets the raw logical count.</summary>
        public long? Count { get; set; }

        /// <summary>Gets or sets the raw original-start bound.</summary>
        public DateTime? LastStartUtc { get; set; }

        /// <summary>Gets or sets the raw contribution end.</summary>
        public DateTime? AvailabilityEndUtc { get; set; }
    }

    /// <summary>An exception belonging only to its actual calendar rule.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CalendarExclusion : INativeHostEntity
    {
        /// <summary>Records host construction during the observed terminal.</summary>
        public CalendarExclusion()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the generated host locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the owning calendar rule.</summary>
        public long RuleId { get; set; }

        /// <summary>Gets or sets the raw exception start.</summary>
        public DateTime? FromUtc { get; set; }

        /// <summary>Gets or sets the raw exception end.</summary>
        public DateTime? UntilUtc { get; set; }
    }
}
