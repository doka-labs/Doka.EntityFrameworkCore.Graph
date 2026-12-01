namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphObservedRelationLayoutTests
{
    /// <summary>Uses different principal lookup tuples for the two endpoint occurrences.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LookupEdge
    {
        /// <summary>Gets or sets the physical and named edge identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the alternate source text coordinate.</summary>
        public string FromA { get; set; } = "";

        /// <summary>Gets or sets the first alternate source coordinate.</summary>
        public int FromB { get; set; }

        /// <summary>Gets or sets the direct canonical target identity.</summary>
        public Guid ToId { get; set; }

        /// <summary>Gets or sets the exact alternate-key source navigation.</summary>
        public LookupNode From { get; set; } = null!;

        /// <summary>Gets or sets the direct target navigation.</summary>
        public LookupNode To { get; set; } = null!;
    }

    /// <summary>Selects different source occurrences sharing the same actual table columns.</summary>
    public sealed class AliasGraph : GraphAccess<long, int, long>;

    /// <summary>Owns the shared row and participates as one actual principal occurrence.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AliasOwner
    {
        /// <summary>Gets or sets the physical identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the canonical node coordinate.</summary>
        public int Code { get; set; }

        /// <summary>Gets or sets the alternate lookup coordinate.</summary>
        public long Alt { get; set; }

        /// <summary>Gets or sets the required shared principal.</summary>
        public AliasNode Detail { get; set; } = null!;
    }

    /// <summary>Retains its own model origins for the same physical source columns.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AliasNode
    {
        /// <summary>Gets or sets the physical identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the canonical node coordinate.</summary>
        public int Code { get; set; }

        /// <summary>Gets or sets the alternate lookup coordinate.</summary>
        public long Alt { get; set; }
    }

    /// <summary>References distinct principal source occurrences of shared native columns.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AliasEdge
    {
        /// <summary>Gets or sets the physical and named edge identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the owner principal lookup.</summary>
        public long FromAlt { get; set; }

        /// <summary>Gets or sets the dependent principal lookup.</summary>
        public long ToAlt { get; set; }

        /// <summary>Gets or sets the owner principal navigation.</summary>
        public AliasOwner From { get; set; } = null!;

        /// <summary>Gets or sets the dependent principal navigation.</summary>
        public AliasNode To { get; set; } = null!;
    }

    /// <summary>Selects an optional shared-table principal through a converted incoming lookup key.</summary>
    public sealed class SharedGraph : GraphAccess<long, int, long>;

    /// <summary>Owns the shared row independently of principal participation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SharedOwner
    {
        /// <summary>Gets or sets the physical identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the optional principal.</summary>
        public SharedNode? Detail { get; set; }
    }

    /// <summary>Declares a required model lookup whose physical shared column can be nullable.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SharedNode
    {
        /// <summary>Gets or sets the shared physical identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the canonical node identity.</summary>
        public int Code { get; set; }

        /// <summary>Gets or sets the converted alternate lookup coordinate.</summary>
        public DateTimeOffset When { get; set; }
    }

    /// <summary>Declares actual incoming alternate-key relationships to a shared principal.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SharedEdge
    {
        /// <summary>Gets or sets the physical and named edge identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the converted source lookup.</summary>
        public DateTimeOffset FromWhen { get; set; }

        /// <summary>Gets or sets the converted target lookup.</summary>
        public DateTimeOffset ToWhen { get; set; }

        /// <summary>Gets or sets the source navigation.</summary>
        public SharedNode From { get; set; } = null!;

        /// <summary>Gets or sets the target navigation.</summary>
        public SharedNode To { get; set; } = null!;
    }
}
