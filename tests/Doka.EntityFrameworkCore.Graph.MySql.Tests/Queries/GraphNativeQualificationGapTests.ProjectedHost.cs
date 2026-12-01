namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeQualificationGapTests
{
    /// <summary>A host entity with its own scope/filter and separate membership in another graph.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ProjectedHost : INativeHostEntity
    {
        /// <summary>Gets or sets the physical host identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the host's independent scoped relationship component.</summary>
        public long HostScope { get; set; }

        /// <summary>Gets or sets the canonical identity used only by the other graph.</summary>
        public long PublicId { get; set; }

        /// <summary>Gets or sets the tenant consumed by the host EF filter.</summary>
        public long TenantId { get; set; }

        /// <summary>Gets or sets the flag consumed by the host EF filter.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets the explicitly requested traversal-data value.</summary>
        public bool Allowed { get; set; }

        /// <summary>Gets or sets the unrelated graph's source-participation predicate value.</summary>
        public bool SecondGraphMember { get; set; }
    }

    /// <summary>A participation node whose required host navigation has independent scope positions.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Participation : INativeHostEntity
    {
        /// <summary>Gets or sets the physical participation identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the participation graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the participation node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the host scope selected by the actual relationship.</summary>
        public long HostScope { get; set; }

        /// <summary>Gets or sets the physical host FK.</summary>
        public long HostStorageId { get; set; }

        /// <summary>Gets or sets the existing required host navigation.</summary>
        public ProjectedHost Host { get; set; } = null!;
    }

    /// <summary>A directed relationship between participation keys.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ParticipationEdge : INativeHostEntity
    {
        /// <summary>Gets or sets the physical edge identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the complete graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the canonical source.</summary>
        public long FromId { get; set; }

        /// <summary>Gets or sets the canonical target.</summary>
        public long ToId { get; set; }
    }

    /// <summary>A host node whose ordinary EF filters read the current pool rental's parameters.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TenantNode : INativeHostEntity
    {
        /// <summary>Gets or sets the physical host identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the complete graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the canonical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the host tenant.</summary>
        public long TenantId { get; set; }

        /// <summary>Gets or sets the host-enabled flag.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>A directed host relationship filtered by the same current tenant and rental flag.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TenantEdge : INativeHostEntity
    {
        /// <summary>Gets or sets the physical host identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the complete graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the canonical source.</summary>
        public long FromId { get; set; }

        /// <summary>Gets or sets the canonical target.</summary>
        public long ToId { get; set; }

        /// <summary>Gets or sets the host tenant.</summary>
        public long TenantId { get; set; }

        /// <summary>Gets or sets the host-enabled flag.</summary>
        public bool Enabled { get; set; }
    }
}
