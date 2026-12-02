namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Captures a standalone fixed address using the provider's configured scalar mapping.</summary>
internal sealed record GraphNativeValueFacts(
    string ColumnType,
    Type ProviderClrType,
    int? MaxLength,
    int? Precision,
    int? Scale,
    bool? Unicode,
    string? Collation,
    ValueConverter? Converter
)
{
    /// <summary>Qualifies a native collation name without parsing a schema-qualified SQL fragment.</summary>
    internal string? CollationSchema { get; init; }

    public bool IsColumnTypeConfigured { get; init; }
    public GraphNativeCharacterSetFacts? CharacterSet { get; init; }
    internal RelationalTypeMapping? Mapping { get; init; }
}
