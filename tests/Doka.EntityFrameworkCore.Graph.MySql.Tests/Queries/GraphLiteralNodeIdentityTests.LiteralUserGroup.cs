namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphLiteralNodeIdentityTests
{
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LiteralUserGroup : INativeHostEntity
    {
        public long Tenant { get; set; }
        public long Source { get; set; }
        public long StorageId { get; set; }
        public long FromStorageId { get; set; }
        public long ToStorageId { get; set; }
        public LiteralUser From { get; set; } = null!;
        public LiteralGroup To { get; set; } = null!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LiteralGroupGroup : INativeHostEntity
    {
        public long Tenant { get; set; }
        public long Source { get; set; }
        public long StorageId { get; set; }
        public long FromStorageId { get; set; }
        public long ToStorageId { get; set; }
        public LiteralGroup From { get; set; } = null!;
        public LiteralGroup To { get; set; } = null!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LiteralUserUser : INativeHostEntity
    {
        public long Tenant { get; set; }
        public long Source { get; set; }
        public long StorageId { get; set; }
        public Guid FromId { get; set; }
        public Guid ToId { get; set; }
    }
}
