namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalModelPolicy
{
    private GraphTimePrecision TimePrecision(
        GraphBoundDefinition definition
    )
    {
        GraphTimePrecision? result = null;

        foreach (var property in TimeProperties(definition))
        {
            var mapping = Mapping(property);
            var precision = (mapping.Converter?.ProviderClrType ?? mapping.ClrType) == typeof(long)
                && mapping.Converter is DateTimeToTicksConverter or DateTimeToBinaryConverter
                    ? GraphTimePrecision.Ticks
                    : QualifyTimeMapping(mapping);

            if (result is not null
                && result != precision)
            {
                throw Unsupported("Active graph time fields require a single qualified stored precision.");
            }

            result = precision;
        }

        return result ?? DefaultTimePrecision;
    }

    /// <summary>Selects graph instant fields independently of duration or calendar-local scalar fields.</summary>
    internal static IEnumerable<IConventionProperty> TimeProperties(
        GraphBoundDefinition definition
    ) => definition
        .Sources
        .SelectMany(source => source.Roles)
        .Where(role => role.Kind is GraphRoleKind.ValidityStart
            or GraphRoleKind.ValidityEnd
            or GraphRoleKind.DurationStart
            or GraphRoleKind.DurationEnd
            or GraphRoleKind.DurationOrigin
            or GraphRoleKind.RecurrenceRead)
        .SelectMany(role => role.Properties)
        .Where(property => (Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType) == typeof(DateTime))
        .Distinct();

    /// <summary>Seals private scalars independently of Host codecs and preserves actual column domains.</summary>
    private void QualifyAdjacency(
        GraphBoundAdjacency adjacency
    )
    {
        foreach (var entity in adjacency.Tables.Values)
        {
            foreach (var property in entity
                .GetProperties()
                .Where(property =>
                    property.FindAnnotation(GraphAdjacencyDescriptor.OperationalAnnotationName)
                        ?.Value is true))
            {
                var mapping = OperationalMapping(property);

                var mutable = (IMutableProperty)property;
                mutable.SetValueConverter(mapping.Converter);
                mutable.SetProviderClrType(mapping.Converter?.ProviderClrType ?? mapping.ClrType);
                mutable.SetColumnType(mapping.StoreType);
                mutable.SetMaxLength(mapping.Size);
                mutable.SetPrecision(mapping.Precision);
                mutable.SetScale(mapping.Scale);
                mutable.SetIsUnicode(mapping.IsUnicode);
                mutable.SetIsFixedLength(mapping.IsFixedLength);
                mutable.SetTypeMapping(mapping);
                ConfigureOperationalIdentity(property);
            }
        }

        // WHY: Use indexed traversal of the column list to copy native facets into selected adjacency columns in their
        // stored order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var columnIndex = 0; columnIndex < adjacency.Columns.Count; columnIndex++)
        {
            var (conventionProperty, source) = adjacency.Columns[columnIndex];

            var entity = (IConventionEntityType)source.DeclaringType;
            var facts = CaptureProperty(entity, source)
                .Single();

            var mapping = Mapping(source);
            GraphModelValidator.ValidateSelectedMapping(source, mapping);
            var mutable = (IMutableProperty)conventionProperty;
            mutable.SetColumnType(mapping.StoreType);
            mutable.SetCollation(facts.Collation);
            mutable.SetTypeMapping(mapping);
        }
    }

    /// <summary>Seals a private protocol scalar without allowing Host default codecs to replace its type.</summary>
    internal void SealOperationalMapping(
        IConventionProperty property
    )
    {
        var mapping = OperationalMapping(property);

        var mutable = (IMutableProperty)property;

        // WHY: Workset operation, scope and sequence values are supplied by Graph. Key discovery
        // can restore conventional OnAdd after their declaration; none is a server allocator.
        mutable.ValueGenerated = ValueGenerated.Never;
        mutable.SetValueConverter(mapping.Converter);
        mutable.SetProviderClrType(mapping.Converter?.ProviderClrType ?? mapping.ClrType);
        mutable.SetColumnType(mapping.StoreType);
        mutable.SetMaxLength(mapping.Size);
        mutable.SetPrecision(mapping.Precision);
        mutable.SetScale(mapping.Scale);
        mutable.SetIsUnicode(mapping.IsUnicode);
        mutable.SetIsFixedLength(mapping.IsFixedLength);
        mutable.SetTypeMapping(mapping);
        ConfigureOperationalIdentity(property);
    }

    /// <summary>Returns the native private scalar codec independently of Host domain defaults.</summary>
    protected virtual RelationalTypeMapping OperationalMapping(
        IConventionProperty property
    ) => Mappings.FindMapping(
            Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType,
            null,
            size: property.GetMaxLength(),
            fixedLength: property.IsFixedLength())
        ?? throw Unsupported("A private operational field has no native scalar mapping.");

    /// <summary>Identifies only the generated private adjacency counters with sole primary keys.</summary>
    protected static bool IsOperationalAllocator(
        IConventionProperty property
    )
    {
        var key = (property.DeclaringType as IReadOnlyEntityType)?.FindPrimaryKey();

        return property.FindAnnotation(GraphAdjacencyDescriptor.OperationalAnnotationName)
                ?.Value is true
            && property.ClrType == typeof(ulong)
            && property.ValueGenerated is ValueGenerated.OnAdd
            && key?.Properties.Count == 1
            && key.Properties[0] == property;
    }

    /// <summary>Lets a native provider explicitly mark the common private allocator column.</summary>
    protected virtual void ConfigureOperationalIdentity(
        IConventionProperty property
    ) { }

    private static bool NeedsFixedAddress(
        GraphBoundDefinition definition
    ) => definition.FixedInstanceKey is not null
        && (definition.PrivateInstanceProofs is not null
            || definition.Sources.Any(source => source.PrivateProofs is not null));

    private GraphNativeValueFacts? FixedAddress(
        GraphBoundDefinition definition
    ) => GraphIndexOwnership
        .ProofEntities(definition)
        .Select(entity => entity.FindProperty("GraphAddress0"))
        .OfType<IConventionProperty>()
        .FirstOrDefault(property => property.ClrType == definition.GraphKeyType) is { } address
        ? CaptureFixedAddress(address)
        : null;
}
