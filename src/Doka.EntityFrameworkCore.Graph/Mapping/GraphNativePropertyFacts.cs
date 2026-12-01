namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Captures one physical column without assuming that a CLR property maps to one table.</summary>
internal sealed record GraphNativePropertyFacts(
    string EntityName,
    string PropertyName,
    string? TableName,
    string? Schema,
    string? ColumnName,
    string? ColumnType,
    string? Collation,
    Type? ProviderClrType,
    bool IsNullable,
    int? MaxLength,
    int? Precision,
    int? Scale,
    bool? Unicode
)
{
    internal GraphNativeCharacterSetFacts? CharacterSet { get; init; }

    /// <summary>Retains only a provider-required unused default on an actual owned staging column.</summary>
    internal string? ExpectedStagingDefaultSql { get; init; }

    /// <summary>Retains the effective selected codec while convention metadata has no published type mapping.</summary>
    internal ValueConverter? SelectedValueConverter { get; init; }

    /// <summary>Records convention-only native proof of collation in the complete column declaration.</summary>
    internal bool CollationInColumnType { get; init; }

    /// <summary>Records convention-only native proof of charset in the complete column declaration.</summary>
    internal bool CharacterSetInColumnType { get; init; }

    /// <summary>Compares physical column facts independently of a materialized mapping object's identity.</summary>
    public bool Equals(
        GraphNativePropertyFacts? other
    ) => ReferenceEquals(this, other)
        || (other is not null
            && EntityName == other.EntityName
            && PropertyName == other.PropertyName
            && TableName == other.TableName
            && Schema == other.Schema
            && ColumnName == other.ColumnName
            && ColumnType == other.ColumnType
            && Collation == other.Collation
            && ProviderClrType == other.ProviderClrType
            && IsNullable == other.IsNullable
            && MaxLength == other.MaxLength
            && Precision == other.Precision
            && Scale == other.Scale
            && Unicode == other.Unicode
            && CharacterSet == other.CharacterSet
            && ExpectedStagingDefaultSql == other.ExpectedStagingDefaultSql);

    /// <summary>Hashes every physical facet without hashing a cached converter reference.</summary>
    public override int GetHashCode()
    {
        // WHY: Generated and ordinary models materialize distinct equivalent converter objects.
        // Full codec expressions are compared in the storage document, independently of native column value equality.
        var hash = new HashCode();
        hash.Add(EntityName);
        hash.Add(PropertyName);
        hash.Add(TableName);
        hash.Add(Schema);
        hash.Add(ColumnName);
        hash.Add(ColumnType);
        hash.Add(Collation);
        hash.Add(ProviderClrType);
        hash.Add(IsNullable);
        hash.Add(MaxLength);
        hash.Add(Precision);
        hash.Add(Scale);
        hash.Add(Unicode);
        hash.Add(CharacterSet);
        hash.Add(ExpectedStagingDefaultSql);

        return hash.ToHashCode();
    }
}
