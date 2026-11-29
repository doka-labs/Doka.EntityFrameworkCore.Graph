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

/// <summary>Owns the qualified native facts; it contains neither services nor operation state.</summary>
internal sealed class GraphProviderModelFacts
{
    internal GraphProviderModelFacts(
        string providerName,
        GraphTimePrecision timePrecision,
        IReadOnlyList<GraphNativePropertyFacts> properties,
        IReadOnlyList<GraphNativeIndexFacts> indexes,
        GraphNativeValueFacts? fixedInstanceKey = null,
        bool requiresAccessPathQualification = false
    )
    {
        ProviderName = providerName;
        TimePrecision = timePrecision;

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        Properties = Array.AsReadOnly(properties.ToArray());

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        Indexes = Array.AsReadOnly(indexes.ToArray());
        FixedInstanceKey = fixedInstanceKey;
        RequiresAccessPathQualification = requiresAccessPathQualification;
    }

    internal string ProviderName { get; }
    internal GraphTimePrecision TimePrecision { get; }
    internal IReadOnlyList<GraphNativePropertyFacts> Properties { get; }
    internal IReadOnlyList<GraphNativeIndexFacts> Indexes { get; }
    internal GraphNativeValueFacts? FixedInstanceKey { get; }
    internal bool RequiresAccessPathQualification { get; }
}

/// <summary>Reads only finalized EF metadata and preserves facets removed from runtime metadata.</summary>
internal sealed class GraphPropertyDescriptor
{
    internal GraphPropertyDescriptor(
        IProperty metadata,
        IReadOnlyList<GraphNativePropertyFacts> nativeFacts
    )
    {
        Metadata = metadata;

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        NativeFacts = Array.AsReadOnly(nativeFacts.ToArray());
    }

    internal IProperty Metadata { get; }
    internal string EntityName => Metadata.DeclaringType.Name;
    internal string Name => Metadata.Name;
    internal Type ClrType => Metadata.ClrType;
    internal bool IsNullable => Metadata.IsNullable;
    internal bool IsShadow => Metadata.IsShadowProperty();
    internal bool IsField => Metadata.FieldInfo is not null;
    internal ValueGenerated ValueGenerated => Metadata.ValueGenerated;
    internal IReadOnlyList<GraphNativePropertyFacts> NativeFacts { get; }

    internal GraphPropertyDescriptor Rebind(
        IModel model
    )
    {
        var property = model
                .FindEntityType(EntityName)
                ?.FindProperty(Name)
            ?? throw new GraphMappingException(
                GraphMappingFailureReason.InvalidManifest,
                $"The actual model does not contain mapped property '{EntityName}.{Name}'.");

        if (property.ClrType != ClrType)
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.CanonicalKeyTypeMismatch,
                $"The actual property '{EntityName}.{Name}' changed its CLR value type.");
        }

        return new GraphPropertyDescriptor(property, NativeFacts);
    }
}
