namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphRoleAcceptanceTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly bool[] s_booleanCasesTrueFalse = [true, false];
    private static readonly string[] s_namesEdgeId = ["EdgeId"];

    private static readonly string[] s_namesFirstKindSecondLocalIdKindFirstLocalIdSecondKind =
    [
        "First.Kind", "Second.LocalId", "Kind", "First.LocalId", "Second.Kind",
    ];

    private static readonly string[] s_namesFromStorageId = ["FromStorageId"];
    private static readonly string[] s_namesGraphAddress0 = ["GraphAddress0"];
    private static readonly string[] s_namesGraphAddress0OwnerAddress0 = ["GraphAddress0", "OwnerAddress0"];
    private static readonly string[] s_namesGraphIdFromIdToId = ["GraphId", "FromId", "ToId"];
    private static readonly string[] s_namesGraphIdTargetId = ["GraphId", "TargetId"];
    private static readonly string[] s_namesGroupKindGroupLocalId = ["GroupKind", "GroupLocalId"];
    private static readonly string[] s_namesId = ["Id"];
    private static readonly string[] s_namesKindLocalId = ["Kind", "LocalId"];

    private static readonly string[] s_namesKindToLocalIdDirectionFromLocalIdTargetKind =
    [
        "Kind", "ToLocalId", "Direction", "FromLocalId", "TargetKind",
    ];

    private static readonly string[] s_namesMemberKindMemberLocalId = ["MemberKind", "MemberLocalId"];
    private static readonly string[] s_namesOtherGraphIdTargetId = ["OtherGraphId", "TargetId"];
    private static readonly string[] s_namesPartitionIdStorageId = ["PartitionId", "StorageId"];
    private static readonly string[] s_namesPublicId = ["PublicId"];
    private static readonly string[] s_namesRuleId = ["RuleId"];
    private static readonly string[] s_namesRuleKindRuleLocalId = ["RuleKind", "RuleLocalId"];
    private static readonly string[] s_namesShadowFromKindShadowFromLocalId = ["ShadowFromKind", "ShadowFromLocalId"];
    private static readonly string[] s_namesShadowKindShadowLocalId = ["ShadowKind", "ShadowLocalId"];
    private static readonly string[] s_namesShadowTenantShadowSource = ["ShadowTenant", "ShadowSource"];

    private static readonly string[] s_namesShadowTenantShadowSourceShadowKindShadowLocalId =
    [
        "ShadowTenant", "ShadowSource", "ShadowKind", "ShadowLocalId",
    ];

    private static readonly string[] s_namesShadowToKindShadowToLocalId = ["ShadowToKind", "ShadowToLocalId"];
    private static readonly string[] s_namesStorageId = ["StorageId"];
    private static readonly string[] s_namesTargetId = ["TargetId"];
    private static readonly string[] s_namesTenantIdSourceId = ["TenantId", "SourceId"];
    private static readonly string[] s_namesTenantIdSourceIdKindLocalId = ["TenantId", "SourceId", "Kind", "LocalId"];
    private static readonly string[] s_namesToStorageId = ["ToStorageId"];
    private static readonly string[] s_namesUserId = ["UserId"];
}
