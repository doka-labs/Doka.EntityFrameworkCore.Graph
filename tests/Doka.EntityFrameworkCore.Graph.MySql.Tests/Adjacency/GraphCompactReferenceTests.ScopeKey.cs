namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCompactReferenceTests
{
    /// <summary>Preserves literal and mapped graph-scope components.</summary>
    public readonly record struct ScopeKey(
        byte Domain,
        long Tenant,
        long Graph
    );

    /// <summary>Preserves literal selection and native string identity.</summary>
    public readonly record struct NodeKey(
        byte Kind,
        string Name
    );

    /// <summary>Preserves the complete multigraph logical owner.</summary>
    public readonly record struct OriginalKey(
        byte Kind,
        string Name
    );

    /// <summary>Declares a simple graph with no extra host inheritance.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SimpleMapGraph : GraphAccess<ScopeKey, NodeKey>;

    /// <summary>Declares independently named original edges.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class NamedMapGraph : GraphAccess<ScopeKey, NodeKey, OriginalKey>;

    /// <summary>Declares an explicit fixed instance without a Host instance mapping.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FixedMapGraph : GraphAccess<long, NodeKey>;

    /// <summary>Supplies the real host graph instance.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class InstanceRow
    {
        /// <summary>Gets or sets the physical graph coordinate.</summary>
        public long Graph { get; set; }

        /// <summary>Gets or sets the physical tenant coordinate.</summary>
        public long Tenant { get; set; }
    }

    /// <summary>Supplies real mapped nodes, including an isolate.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class NodeRow : INativeHostEntity
    {
        /// <summary>Gets or sets the physical graph coordinate.</summary>
        public long Graph { get; set; }

        /// <summary>Gets or sets the physical tenant coordinate.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the converted physical locator.</summary>
        public Guid Physical { get; set; }

        /// <summary>Gets or sets native canonical string identity.</summary>
        public string Name { get; set; } = "";

        /// <summary>Gets or sets participation.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Supplies the first independent physical original population.</summary>
    public sealed class OriginalA : INativeHostEntity
    {
        /// <summary>Gets or sets the physical graph coordinate.</summary>
        public long Graph { get; init; }

        /// <summary>Gets or sets the physical tenant coordinate.</summary>
        public long Tenant { get; init; }

        /// <summary>Gets or sets the converted physical locator.</summary>
        public Guid Physical { get; init; }

        /// <summary>Gets or sets logical original identity.</summary>
        public string Name { get; init; } = "";

        /// <summary>Gets or sets the source component.</summary>
        public string From { get; init; } = "";

        /// <summary>Gets or sets the target component.</summary>
        public string To { get; init; } = "";

        /// <summary>Gets or sets participation.</summary>
        public bool Enabled { get; init; }
    }

    /// <summary>Supplies the second independent physical original population.</summary>
    public sealed class OriginalB : INativeHostEntity
    {
        /// <summary>Gets or sets the physical graph coordinate.</summary>
        public long Graph { get; init; }

        /// <summary>Gets or sets the physical tenant coordinate.</summary>
        public long Tenant { get; init; }

        /// <summary>Gets or sets the converted physical locator.</summary>
        public Guid Physical { get; init; }

        /// <summary>Gets or sets logical original identity.</summary>
        public string Name { get; init; } = "";

        /// <summary>Gets or sets the source component.</summary>
        public string From { get; init; } = "";

        /// <summary>Gets or sets the target component.</summary>
        public string To { get; init; } = "";

        /// <summary>Gets or sets participation.</summary>
        public bool Enabled { get; init; }
    }
}
