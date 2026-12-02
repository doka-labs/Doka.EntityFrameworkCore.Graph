namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphBroadWorksetTests
{
    /// <summary>Retains full text canonical identities behind independent numeric host locators.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BroadNode : INativeHostEntity
    {
        /// <summary>Gets or sets the physical host locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the ordinary numeric graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the complete native text graph scope.</summary>
        public string Scope { get; set; } = string.Empty;

        /// <summary>Gets or sets the complete native node identity.</summary>
        public string Id { get; set; } = string.Empty;
    }

    /// <summary>Stores full native endpoint identities without a prefix or surrogate graph identity.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BroadEdge : INativeHostEntity
    {
        /// <summary>Gets or sets the physical host locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the ordinary numeric graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the complete native text graph scope.</summary>
        public string Scope { get; set; } = string.Empty;

        /// <summary>Gets or sets the complete source identity.</summary>
        public string From { get; set; } = string.Empty;

        /// <summary>Gets or sets the complete target identity.</summary>
        public string To { get; set; } = string.Empty;
    }
}
