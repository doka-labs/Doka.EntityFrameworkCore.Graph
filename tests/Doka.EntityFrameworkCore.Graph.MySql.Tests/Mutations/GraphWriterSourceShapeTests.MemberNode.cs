namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriterSourceShapeTests
{
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class MemberNode : HierarchyNode
    {
        public string MemberNote { get; set; } = string.Empty;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class OtherNode : HierarchyNode
    {
        public string OtherNote { get; set; } = string.Empty;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class SharedOwner : INativeHostEntity
    {
        public long StorageId { get; set; }
        public long GraphId { get; set; }
        public Guid PublicId { get; set; }
        public long TenantId { get; set; }
        public bool Deleted { get; set; }
        public long Version { get; set; }
        public string Payload { get; set; } = string.Empty;
        public SharedDetail Detail { get; set; } = null!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class SharedDetail : INativeHostEntity
    {
        public long StorageId { get; set; }
        public bool Enabled { get; set; }
        public long Version { get; set; }
        public string Payload { get; set; } = string.Empty;
    }

    private sealed class ViewRow : INativeHostEntity
    {
        public long StorageId { get; init; }
        public long GraphId { get; init; }
        public Guid PublicId { get; init; }
        public long TenantId { get; init; }
        public bool Enabled { get; init; }
        public bool Deleted { get; init; }
        public long Version { get; init; }
        public string Payload { get; init; } = string.Empty;
    }
}
