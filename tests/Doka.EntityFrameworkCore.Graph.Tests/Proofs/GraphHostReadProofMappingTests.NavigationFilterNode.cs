namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostReadProofMappingTests
{
    /// <summary>Reads participation through an actual mapped reference navigation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class NavigationFilterNode
    {
        /// <summary>Gets or sets the physical locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph domain.</summary>
        public long ScopeId { get; set; }

        /// <summary>Gets or sets the canonical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the actual relationship coordinate.</summary>
        public long RuleId { get; set; }

        /// <summary>Gets or sets the mapped participation rule.</summary>
        public required NavigationFilterRule Rule { get; set; }
    }

    /// <summary>Declares complete coverage for the foreign participation writer.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class NavigationFilterRule
    {
        /// <summary>Gets or sets the physical locator.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the declared affected graph domain.</summary>
        public long ScopeId { get; set; }

        /// <summary>Gets or sets the foreign participation input.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets an input covered conservatively by the explicit dependency.</summary>
        public string? Payload { get; set; }
    }

    /// <summary>Selects a source with an explicitly covered foreign filter dependency.</summary>
    public sealed class NavigationFilterGraph : GraphAccess<long, long>;

    /// <summary>Provides the native creation metadata under test.</summary>
    public sealed class CreationGraph : GraphAccess<long, long>;

    /// <summary>Provides an independently trivial definition in a mixed generated model.</summary>
    public sealed class OtherCreationGraph : GraphAccess<long, long>;

    /// <summary>Owns the declared graph and optional Host proof components.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CreationScope
    {
        /// <summary>Gets or sets the graph identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the Host version.</summary>
        public long Revision { get; set; }

        /// <summary>Gets or sets the Host lifetime identity.</summary>
        public Guid Incarnation { get; set; }
    }

    /// <summary>Supplies distinct actual insertion destinations without invoking a Host constructor.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public class CreationNode
    {
        /// <summary>Gets or sets the actual physical primary key.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph identity.</summary>
        public long ScopeId { get; set; }

        /// <summary>Gets or sets the canonical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the independently configured client-generated destination.</summary>
        public Guid ClientId { get; set; }

        /// <summary>Gets or sets a computed, ignored or client-only generated destination.</summary>
        public long Auxiliary { get; set; }

        /// <summary>Gets or sets the explicit Data destination.</summary>
        public string? Text { get; set; }
    }

    /// <summary>Provides an actual selected TPH leaf for discriminator retention.</summary>
    public sealed class DerivedCreationNode : CreationNode;

    /// <summary>Provides a separate trivial source without native generation or defaults.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class OtherCreationNode
    {
        /// <summary>Gets or sets the node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the graph identity.</summary>
        public long ScopeId { get; set; }
    }
}
