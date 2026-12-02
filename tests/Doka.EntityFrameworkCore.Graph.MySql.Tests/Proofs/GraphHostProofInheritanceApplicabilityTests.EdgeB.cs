namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofInheritanceApplicabilityTests
{
    /// <summary>Supplies B's independently mapped flat edge source.</summary>
    public sealed class EdgeB
    {
        /// <summary>Gets or sets its complete physical and canonical edge identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets its graph coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets its source node.</summary>
        public long From { get; set; }

        /// <summary>Gets or sets its target node.</summary>
        public long To { get; set; }
    }

    /// <summary>Owns the selected logical population in a genuinely shared physical row.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SplitPrincipal
    {
        /// <summary>Gets or sets the physical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets its graph coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the selected physical value.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets the required actual table-split dependent.</summary>
        public required SplitAlias Alias { get; set; }
    }

    /// <summary>Can write the exact same physical graph and value columns through another actual EF root.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SplitAlias
    {
        /// <summary>Gets or sets the shared physical identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the actual shared graph coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the actual shared selected value.</summary>
        public bool Enabled { get; set; }
    }
}
