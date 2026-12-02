namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphObservedProjectionTests
{
    /// <summary>Provides inherited principal coordinates and genuine Host visibility.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public class PrincipalBase : INativeHostEntity, IStorageAlias
    {
        /// <summary>Gets or sets physical identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the alternate native FK value.</summary>
        public string Alternate { get; set; } = string.Empty;

        /// <summary>Gets or sets inherited canonical text.</summary>
        public string Tag { get; set; } = string.Empty;

        /// <summary>Gets or sets actual ordinary Host visibility.</summary>
        public bool Visible { get; set; }

        /// <inheritdoc />
        long IStorageAlias.StorageId => -7;
    }

    /// <summary>Declares a same-name member which is not the mapped property definition.</summary>
    public interface IStorageAlias
    {
        /// <summary>Gets a distinct unmapped view of a row.</summary>
        long StorageId { get; }
    }

    /// <summary>Supplies an unrelated same-name field without granting a source-entity cast.</summary>
    public sealed class ForeignStorage
    {
        /// <summary>Retains the unrelated field value.</summary>
        internal long StorageId = -7;
    }

    /// <summary>Uses a nonnullable model value in a physically nullable inherited table.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Principal : PrincipalBase
    {
        /// <summary>Gets or sets the original canonical code.</summary>
        public long Code { get; set; }
    }

    /// <summary>Reads the same physical column through a different actual mapped converter.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AliasPrincipal : PrincipalBase
    {
        /// <summary>Gets or sets the independently converted Host version.</summary>
        public long DecodedCode { get; set; }

        /// <summary>Gets or sets the compatible canonical coordinate independently of the Host version codec.</summary>
        public long CanonicalCode { get; set; }
    }

    /// <summary>Declares two independent navigation occurrences of the same actual principal source.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Relationship : INativeHostEntity
    {
        /// <summary>Gets or sets physical identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets source alternate identity.</summary>
        public string FromAlternate { get; set; } = string.Empty;

        /// <summary>Gets or sets target alternate identity.</summary>
        public string ToAlternate { get; set; } = string.Empty;

        /// <summary>Gets or sets the source principal.</summary>
        public Principal From { get; set; } = null!;

        /// <summary>Gets or sets the target principal.</summary>
        public Principal To { get; set; } = null!;
    }

    /// <summary>Declares a different source layout for the sibling's shared physical code.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AliasRelationship : INativeHostEntity
    {
        /// <summary>Gets or sets physical identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets source alternate identity.</summary>
        public string FromAlternate { get; set; } = string.Empty;

        /// <summary>Gets or sets target alternate identity.</summary>
        public string ToAlternate { get; set; } = string.Empty;

        /// <summary>Gets or sets the source principal.</summary>
        public AliasPrincipal From { get; set; } = null!;

        /// <summary>Gets or sets the target principal.</summary>
        public AliasPrincipal To { get; set; } = null!;
    }
}
