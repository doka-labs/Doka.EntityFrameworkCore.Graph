namespace Doka.EntityFrameworkCore.Graph.Tests;

public readonly record struct FamilyId(Guid Value);

public readonly record struct PersonId(Guid Value);

public readonly record struct MembershipId(Guid Value);

public readonly record struct ScopeKey(
    Guid TenantId,
    Guid SourceId
);

public readonly record struct ResourceKey(
    byte Kind,
    long LocalId
);

public sealed class FamilyIdConverter : ValueConverter<FamilyId, Guid>
{
    public FamilyIdConverter() : base(value => value.Value, value => new FamilyId(value)) { }
}

public sealed class PersonIdConverter : ValueConverter<PersonId, Guid>
{
    public PersonIdConverter() : base(value => value.Value, value => new PersonId(value)) { }
}

public sealed class MembershipIdConverter : ValueConverter<MembershipId, Guid>
{
    public MembershipIdConverter() : base(value => value.Value, value => new MembershipId(value)) { }
}

public sealed class DurationTicksConverter : ValueConverter<TimeSpan, long>
{
    public DurationTicksConverter() : base(value => value.Ticks, value => TimeSpan.FromTicks(value)) { }
}

public sealed class UtcDateTimeConverter : ValueConverter<DateTime, DateTime>
{
    public UtcDateTimeConverter()
        : base(value => value.ToUniversalTime(), value => DateTime.SpecifyKind(value, DateTimeKind.Utc)) { }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class FamilyGraph : GraphAccess<FamilyId, PersonId>;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimGraph : GraphAccess<ScopeKey, ResourceKey, MembershipId>
{
    public static readonly GraphData<RelationValues> Relations = new("relations");
    public static readonly GraphData<OptionalRelationValues> OptionalRelations = new("optional-relations");
    public static readonly GraphData<string?> Note = new("note");
    public static readonly GraphCosts<decimal> Assignment = GraphCosts.Decimal("assignment");
    public static readonly GraphSignedCosts<long> Adjustment = GraphCosts.SignedInt64("adjustment");
}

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

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class MixedGraph : GraphAccess<Guid, long>;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ShadowGraph : GraphAccess<Guid, long>;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class FixedGraph : GraphAccess<FamilyId, long>;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class BasicGraph : GraphAccess<Guid, long>;

public sealed class WrongKeyGraph : GraphAccess<Guid, Guid>;

public sealed class ComponentOwnerGraph : GraphAccess<ScopeKey, ResourceKey, ResourceKey>;

public sealed record RelationValues(
    string Origin,
    string? Note
);

public sealed record OptionalRelationValues(
    GraphValue<string> Origin,
    GraphValue<string?> Note
);

public sealed record ScheduleValues(
    string TimeZoneId,
    DayOfWeek Day,
    TimeSpan Start,
    TimeSpan End
);

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class FamilyTree
{
    public FamilyId Id { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class FamilyMember
{
    public FamilyId FamilyTreeId { get; set; }
    public PersonId UserId { get; set; }
    public FamilyUser User { get; set; } = null!;
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class FamilyUser
{
    public PersonId Id { get; set; }
    public string DisplayName { get; set; } = string.Empty;
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class FamilyRelation
{
    public FamilyId FamilyTreeId { get; set; }
    public PersonId ParentUserId { get; set; }
    public PersonId ChildUserId { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class SourceScope
{
    public Guid TenantId { get; set; }
    public Guid SourceId { get; set; }
    public bool IsActive { get; set; }
    public long Revision { get; set; }
    public Guid Incarnation { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ResourceRow
{
    public Guid TenantId { get; set; }
    public Guid SourceId { get; set; }
    public byte Kind { get; set; }
    public long LocalId { get; set; }
    public bool IsActive { get; set; }
    public long Revision { get; set; }
    public Guid Incarnation { get; set; }
    public ScimUser? User { get; set; }
    public ScimGroup? Group { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimUser
{
    public Guid TenantId { get; set; }
    public Guid SourceId { get; set; }
    public byte Kind { get; set; }
    public long LocalId { get; set; }
    public string UserName { get; set; } = string.Empty;
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimGroup
{
    public Guid TenantId { get; set; }
    public Guid SourceId { get; set; }
    public byte Kind { get; set; }
    public long LocalId { get; set; }
    public string DisplayName { get; set; } = string.Empty;
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class MembershipRow
{
    public Guid TenantId { get; set; }
    public Guid SourceId { get; set; }
    public MembershipId Id { get; set; }
    public byte MemberKind { get; set; }
    public long MemberLocalId { get; set; }
    public byte GroupKind { get; set; }
    public long GroupLocalId { get; set; }
    public ResourceRow Member { get; set; } = null!;
    public ResourceRow Group { get; set; } = null!;
    public string Origin { get; set; } = string.Empty;
    public string? Note { get; set; }
    public decimal? Cost { get; set; }
    public long Adjustment { get; set; }
    public long Revision { get; set; }
    public Guid Incarnation { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class RouteScope
{
    public Guid Id { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class RouteNode
{
    public Guid GraphId { get; set; }
    public Guid Id { get; set; }
    public bool HasAvailability { get; set; }
    public DateTime? OpenFromUtc { get; set; }
    public DateTime? OpenUntilUtc { get; set; }
    public TimeSpan MinimumTransfer { get; set; }
    public TimeSpan? MaximumWait { get; set; }
}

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

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class EdgeWindow
{
    public long StorageId { get; set; }
    public bool Enabled { get; set; }
    public Guid GraphId { get; set; }
    public Guid EdgeId { get; set; }
    public DateTime? FromUtc { get; set; }
    public DateTime? UntilUtc { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class DurationRow
{
    public long StorageId { get; set; }
    public Guid GraphId { get; set; }
    public Guid EdgeId { get; set; }
    public DateTime? FromUtc { get; set; }
    public DateTime? UntilUtc { get; set; }
    public GraphDurationSectionKind Kind { get; set; }
    public TimeSpan BaseDuration { get; set; }
    public DateTime OriginUtc { get; set; }
    public long ChangeTicks { get; set; }
    public long ElapsedTicks { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class PeriodicRow
{
    public Guid GraphId { get; set; }
    public Guid Id { get; set; }
    public Guid EdgeId { get; set; }
    public DateTime? FirstFromUtc { get; set; }
    public DateTime? FirstUntilUtc { get; set; }
    public TimeSpan Period { get; set; }
    public DateTime? UntilUtc { get; set; }
    public long? Count { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class RuleExclusion
{
    public long StorageId { get; set; }
    public Guid GraphId { get; set; }
    public Guid RuleId { get; set; }
    public DateTime? FromUtc { get; set; }
    public DateTime? UntilUtc { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class CalendarExclusion
{
    public long StorageId { get; set; }
    public Guid GraphId { get; set; }
    public Guid EdgeId { get; set; }
    public DateTime? FromUtc { get; set; }
    public DateTime? UntilUtc { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class BasicScope
{
    public Guid Id { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class BasicNode
{
    public long StorageId { get; set; }
    public Guid GraphId { get; set; }
    public long Id { get; set; }
    public int Rank { get; set; }
    public long TenantId { get; set; }
    public bool IsActive { get; set; }
    public long Revision { get; set; }
    public Guid Incarnation { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class BasicEdge
{
    public long StorageId { get; set; }
    public Guid GraphId { get; set; }
    public long FromId { get; set; }
    public long ToId { get; set; }
    public EdgeKind Kind { get; set; }
    public string? Note { get; set; }
    public byte[]? BinaryPayload { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ShadowNode
{
    // WHY: EF maps this field by its name; an auto-property would turn that role into shadow state.
    private long _nodeCode;

    public long StorageId { get; set; }
    public long DebugCode => _nodeCode;

    public void SetCode(
        long value
    ) => _nodeCode = value;
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class FixedNode
{
    public long Id { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class FixedEdge
{
    public long FromId { get; set; }
    public long ToId { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ComponentWindow
{
    public long StorageId { get; set; }
    public Guid TenantId { get; set; }
    public Guid SourceId { get; set; }
    public byte Kind { get; set; }
    public long LocalId { get; set; }
    public DateTime? FromUtc { get; set; }
    public DateTime? UntilUtc { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ComponentRule
{
    public long StorageId { get; set; }
    public Guid TenantId { get; set; }
    public Guid SourceId { get; set; }
    public byte Kind { get; set; }
    public long LocalId { get; set; }
    public byte RuleKind { get; set; }
    public long RuleLocalId { get; set; }
    public DateTime? FromUtc { get; set; }
    public DateTime? UntilUtc { get; set; }
    public TimeSpan Period { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ComponentExclusion
{
    public long StorageId { get; set; }
    public Guid TenantId { get; set; }
    public Guid SourceId { get; set; }
    public byte Kind { get; set; }
    public long LocalId { get; set; }
    public DateTime? FromUtc { get; set; }
    public DateTime? UntilUtc { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ComponentDuration
{
    public long StorageId { get; set; }
    public Guid TenantId { get; set; }
    public Guid SourceId { get; set; }
    public byte Kind { get; set; }
    public long LocalId { get; set; }
    public DateTime? FromUtc { get; set; }
    public DateTime? UntilUtc { get; set; }
    public GraphDurationSectionKind SectionKind { get; set; }
    public TimeSpan BaseDuration { get; set; }
    public DateTime OriginUtc { get; set; }
    public long ChangeTicks { get; set; }
    public long ElapsedTicks { get; set; }
}

public sealed class TextGraph : GraphAccess<Guid, string>;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class TextNode
{
    public long StorageId { get; set; }
    public string Id { get; set; } = string.Empty;
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class TextEdge
{
    public long StorageId { get; set; }
    public string FromId { get; set; } = string.Empty;
    public string ToId { get; set; } = string.Empty;
}

public sealed class ShadowComponentGraph : GraphAccess<ScopeKey, ResourceKey, MembershipId>;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ShadowComponentWindow
{
    public long StorageId { get; set; }
    public DateTime? FromUtc { get; set; }
    public DateTime? UntilUtc { get; set; }
}

public sealed class ProjectionGraph : GraphAccess<Guid, long>;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ProjectionParticipation
{
    public long StorageId { get; set; }
    public Guid GraphId { get; set; }
    public Guid OtherGraphId { get; set; }
    public long Id { get; set; }
    public long TargetId { get; set; }
    public ProjectionTarget Entity { get; set; } = null!;
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ProjectionTarget
{
    public long StorageId { get; set; }
    public Guid PartitionId { get; set; }
    public long Id { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class GlobalEndpointEdge
{
    public long StorageId { get; set; }
    public Guid GraphId { get; set; }
    public long FromId { get; set; }
    public long ToId { get; set; }
    public BasicNode Source { get; set; } = null!;
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class JoinedSimpleGraph : GraphAccess<ScopeKey, Guid>;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class JoinedMultiGraph : GraphAccess<ScopeKey, Guid, Guid>;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class JoinedNode
{
    public long StorageId { get; set; }
    public Guid TenantId { get; set; }
    public Guid SourceId { get; set; }
    public Guid PublicId { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class JoinedEdge
{
    public long StorageId { get; set; }
    public Guid TenantId { get; set; }
    public Guid SourceId { get; set; }
    public Guid PublicId { get; set; }
    public long FromStorageId { get; set; }
    public long ToStorageId { get; set; }
    public JoinedNode Source { get; set; } = null!;
    public JoinedNode Target { get; set; } = null!;
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class JoinedWindow
{
    public long StorageId { get; set; }
    public Guid TenantId { get; set; }
    public Guid SourceId { get; set; }
    public Guid First { get; set; }
    public Guid Second { get; set; }
    public EdgeKind Kind { get; set; }
    public DateTime? FromUtc { get; set; }
    public DateTime? UntilUtc { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class JoinedDuration
{
    public long StorageId { get; set; }
    public Guid TenantId { get; set; }
    public Guid SourceId { get; set; }
    public Guid First { get; set; }
    public Guid Second { get; set; }
    public EdgeKind Kind { get; set; }
    public DateTime? FromUtc { get; set; }
    public DateTime? UntilUtc { get; set; }
    public GraphDurationSectionKind SectionKind { get; set; }
    public TimeSpan BaseDuration { get; set; }
    public DateTime OriginUtc { get; set; }
    public long ChangeTicks { get; set; }
    public long ElapsedTicks { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class OwnerDirectedGraph : GraphAccess<ScopeKey, ResourceKey>;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class OwnerUndirectedGraph : GraphAccess<ScopeKey, ResourceKey>;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class OwnerMixedGraph : GraphAccess<ScopeKey, ResourceKey>;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class OwnerNode
{
    public long StorageId { get; set; }
    public Guid TenantId { get; set; }
    public Guid SourceId { get; set; }
    public byte Kind { get; set; }
    public long LocalId { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class OwnerFixedEdge
{
    public long StorageId { get; set; }
    public Guid TenantId { get; set; }
    public Guid SourceId { get; set; }
    public byte FromKind { get; set; }
    public long FromLocalId { get; set; }
    public byte TargetKind { get; set; }
    public long ToLocalId { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class OwnerMixedEdge
{
    public long StorageId { get; set; }
    public Guid TenantId { get; set; }
    public Guid SourceId { get; set; }
    public byte FromKind { get; set; }
    public long FromLocalId { get; set; }
    public byte TargetKind { get; set; }
    public long ToLocalId { get; set; }
    public EdgeKind Direction { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class OwnerWindow
{
    public long StorageId { get; set; }
    public Guid TenantId { get; set; }
    public Guid SourceId { get; set; }
    public byte Kind { get; set; }
    public long FromLocalId { get; set; }
    public byte TargetKind { get; set; }
    public long ToLocalId { get; set; }
    public EdgeKind Direction { get; set; }
    public bool Participates { get; set; }
    public DateTime? FromUtc { get; set; }
    public DateTime? UntilUtc { get; set; }
}

public readonly record struct OwnerAliasNodeKey(
    EdgeKind Kind,
    long LocalId
)
{
    public EdgeKind ExtraKind => Kind;
}

public sealed class OwnerMalformedGraph : GraphAccess<ScopeKey, OwnerAliasNodeKey>;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class OwnerAliasNode
{
    public long StorageId { get; set; }
    public Guid TenantId { get; set; }
    public Guid SourceId { get; set; }
    public EdgeKind Kind { get; set; }
    public long LocalId { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class OwnerAliasEdge
{
    public long StorageId { get; set; }
    public Guid TenantId { get; set; }
    public Guid SourceId { get; set; }
    public EdgeKind FromKind { get; set; }
    public long FromLocalId { get; set; }
    public EdgeKind ToKind { get; set; }
    public long ToLocalId { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class OwnerAliasWindow
{
    public long StorageId { get; set; }
    public Guid TenantId { get; set; }
    public Guid SourceId { get; set; }
    public EdgeKind FromKind { get; set; }
    public long FromLocalId { get; set; }
    public EdgeKind ToKind { get; set; }
    public long ToLocalId { get; set; }
    public EdgeKind WrongRoot { get; set; }
    public DateTime? FromUtc { get; set; }
    public DateTime? UntilUtc { get; set; }
}

public sealed class MappingCaptureProbe
{
    // WHY: The field keyword would drop readonly; a get-only class property gets a mutable backing field.
    // ReSharper disable once ReplaceWithFieldKeyword
    private readonly MappingContext _context;

    public MappingCaptureProbe(
        MappingContext context
    )
    {
        _context = context;
    }

    public int GetterCalls { get; private set; }
    public int SnapshotCalls { get; private set; }

    public MappingContext Context
    {
        get
        {
            GetterCalls++;

            return _context;
        }
    }

    public string? Snapshot(
        string? value
    )
    {
        SnapshotCalls++;

        return value;
    }

    public long SnapshotKey(
        long value
    )
    {
        SnapshotCalls++;

        return value;
    }
}

public static class CapturingConverterProbe
{
    // WHY: The static model callback that reads this probe is shared by every test in the process and receives no test
    // context; AsyncLocal scopes the probe to the current test's asynchronous flow.
    public static readonly AsyncLocal<MappingCaptureProbe?> Current = new();
}

public sealed class CapturingFamilyIdConverter : ValueConverter<FamilyId, Guid>
{
    // WHY: EF Core creates this converter through HaveConversion<CapturingFamilyIdConverter>().
    // ReSharper disable once UnusedMember.Global
    public CapturingFamilyIdConverter() : this(
        CapturingConverterProbe.Current.Value
        ?? throw new InvalidOperationException("The capture probe was not configured.")) { }

    private CapturingFamilyIdConverter(
        MappingCaptureProbe probe
    ) : base(
        value => probe.Context.TenantId == 0
            ? value.Value
            : Guid.Empty,
        value => new FamilyId(value)) { }
}

public static class NormalizingBinarySnapshotProbe
{
    private static int s_calls;

    public static int Calls => Volatile.Read(ref s_calls);
    public static void Reset() => Interlocked.Exchange(ref s_calls, 0);

    public static byte[]? Snapshot(
        byte[]? value
    )
    {
        if (value is null)
        {
            return null;
        }

        Interlocked.Increment(ref s_calls);

        return [value[0]];
    }
}

public static class AmbiguousKnownTypeProbe
{
    // WHY: The static model callback that reads this probe is shared by every test in the process and receives no test
    // context; AsyncLocal scopes the probe to the current test's asynchronous flow.
    public static readonly AsyncLocal<Type?> Current = new();

    // WHY: GraphCompiledModelTests substitutes this member into generated model source.
    // ReSharper disable once UnusedMember.Global
    public static Type ClrType => Current.Value
        ?? throw new InvalidOperationException("The duplicate CLR identity probe was not configured.");
}

public sealed class CountedFamilyIdConverter : ValueConverter<FamilyId, Guid>
{
    public CountedFamilyIdConverter() : base(
        value => value.Value,
        value => FixedKeyReconstructionProbe.FromProvider(value)) { }
}

public static class FixedKeyReconstructionProbe
{
    private static int s_calls;

    public static int Calls => Volatile.Read(ref s_calls);
    public static void Reset() => Interlocked.Exchange(ref s_calls, 0);

    public static FamilyId FromProvider(
        Guid value
    )
    {
        Interlocked.Increment(ref s_calls);

        return new FamilyId(value);
    }
}
