namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Defines the closed primitive format and the common metadata drift check.</summary>
internal static class GraphManifest
{
    internal const string AnnotationName = "Doka:Graph:Manifest";

    internal const string PendingAnnotationName = "Doka:Graph:PendingBindings";

    // WHY: No older format has been released. One complete grammar avoids maintaining
    // feature-dependent historical encodings for the same graph model.
    internal const int Version = 5;
    internal const int StorageFormat = 4;
    internal const int CanonicalKeyFormat = 3;
    internal const int StorageKeyFormat = 2;

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    internal static string Fingerprint(
        IModel model,
        IReadOnlyList<GraphModelDescriptor> descriptors
    )
    {
        var selected = descriptors
            .SelectMany(GraphModelFactSelection.SelectedProperties)
            .ToHashSet();

        var worksets = descriptors
            .SelectMany(descriptor => descriptor.Workset.Entities)
            .ToArray();

        selected.UnionWith(worksets.SelectMany(entity => entity.GetProperties()));

        var sourceNames = descriptors
            .SelectMany(descriptor =>
                descriptor.Sources.Select(source => source.Metadata.Name))
            .ToHashSet(StringComparer.Ordinal);

        var entityNames = sourceNames
            .Concat(selected.Select(property => property.DeclaringType.Name))
            .Concat(worksets.Select(entity => entity.Name))
            .ToHashSet(StringComparer.Ordinal);

        // WHY: A usable host index may add payload suffix columns whose physical width is still consumed.
        var physical = selected
            .Concat(
                model
                    .GetEntityTypes()
                    .Where(entity => entityNames.Contains(entity.Name))
                    .SelectMany(entity => entity
                        .GetIndexes()
                        .Where(index => selected.Contains(index.Properties[0]))
                        .SelectMany(index => index.Properties)))
            .ToHashSet();

        var entities = model
            .GetEntityTypes()
            .Where(entity => entityNames.Contains(entity.Name))
            .OrderBy(entity => entity.Name, StringComparer.Ordinal)
            .Select(entity => new[]
            {
                entity.Name,
                entity.GetTableName(),
                entity.GetSchema(),
                entity.GetViewName(),
                entity.GetViewSchema(),
                entity.FindPrimaryKey() is not null,
                entity.FindAnnotation(GraphWorksetDescriptor.AnnotationName)
                    ?.Value,
                entity
                    .GetMappingFragments(StoreObjectType.Table)
                    .OrderBy(
                        fragment => fragment.StoreObject.Schema,
                        StringComparer.Ordinal)
                    .ThenBy(fragment => fragment.StoreObject.Name, StringComparer.Ordinal)
                    .Select(fragment => new object?[] { fragment.StoreObject.Schema, fragment.StoreObject.Name })
                    .ToArray(),
                entity
                    .GetProperties()
                    .Where(property => physical.Contains(property)
                        || (sourceNames.Contains(entity.Name)
                            && (!property.IsNullable
                                || property.ValueGenerated != ValueGenerated.Never
                                || GraphModelValidator.HasDefault(property))))
                    .OrderBy(property => property.Name, StringComparer.Ordinal)
                    .Select(property => new[]
                    {
                        property.Name,
                        GraphCompiledModelBindings.TypeToken(property.ClrType),
                        property.IsNullable,
                        (int)property.ValueGenerated,
                        (int)property.GetBeforeSaveBehavior(),
                        (int)property.GetAfterSaveBehavior(),
                        property.GetDefaultValueSql(),
                        property.GetComputedColumnSql(),
                        property.FindAnnotation("Relational:DefaultValue") is { } defaultValue
                            ? ScalarStamp(defaultValue.Value)
                            : null,
                        physical.Contains(property)
                            ? new object?[]
                            {
                                property.GetColumnName(),
                                property.FindAnnotation("Relational:ColumnType")
                                    ?.Value as string,
                                property.GetCollation(),
                                property.GetMaxLength(),
                                property.GetPrecision(),
                                property.GetScale(),
                                property.IsUnicode(),
                                property.GetValueConverter() is { } converter
                                    ? RuntimeHelpers.GetHashCode(converter)
                                    : 0,
                            }
                            : null,
                    })
                    .ToArray(),
                entity
                    .GetKeys()
                    .Where(key => key.Properties.Any(selected.Contains))
                    .OrderBy(
                        key => string.Join("\0", key.Properties.Select(property => property.Name)),
                        StringComparer.Ordinal)
                    .Select(key => new object?[]
                    {
                        key.GetName(),
                        key.IsPrimaryKey(),
                        key
                            .Properties
                            .Select(property => property.Name)
                            .ToArray(),
                    })
                    .ToArray(),
                entity
                    .GetIndexes()
                    .Where(index => selected.Contains(index.Properties[0]))
                    .OrderBy(index => index.Name, StringComparer.Ordinal)
                    .ThenBy(
                        index => string.Join("\0", index.Properties.Select(property => property.Name)),
                        StringComparer.Ordinal)
                    .Select(index => new object?[]
                    {
                        index.Name,
                        index.GetDatabaseName(),
                        index.IsUnique,
                        index
                            .Properties
                            .Select(property => property.Name)
                            .ToArray(),
                        index.IsDescending?.ToArray(),
                        index.GetFilter(),
                    })
                    .ToArray(),
                entity
                    .GetForeignKeys()
                    .Where(key => key.Properties.Any(selected.Contains)
                        || key.PrincipalKey.Properties.Any(selected.Contains))
                    .OrderBy(
                        key =>
                            string.Join("\0", key.Properties.Select(property => property.Name)),
                        StringComparer.Ordinal)
                    .Select(key => new object?[]
                    {
                        key
                            .Properties
                            .Select(property => property.Name)
                            .ToArray(),
                        key.PrincipalEntityType.Name,
                        key
                            .PrincipalKey
                            .Properties
                            .Select(property => property.Name)
                            .ToArray(),
                        (int)key.DeleteBehavior,
                        key.IsRequired,
                        key.IsUnique,
                    })
                    .ToArray(),
                entity.FindAnnotation(GraphAdjacencyDescriptor.AnnotationName)
                    ?.Value is not null
                || entity.Name.StartsWith("Doka:Graph:Proof:", StringComparison.Ordinal)
                    ? entity
                        .GetCheckConstraints()
                        .Select(check => check.Sql)
                        .Order(StringComparer.Ordinal)
                        .ToArray()
                    : null,
            })
            .ToArray();

        var bytes = JsonSerializer.SerializeToUtf8Bytes(
            new object?[]
            {
                entities,
                descriptors
                    .SelectMany(descriptor => descriptor.Sources.SelectMany(source =>
                        new[] { source.GraphKey, source.Key, source.SourceKey, source.TargetKey }
                            .Concat(source.Roles.Select(role => role.KeyBinding))))
                    .OfType<GraphKeyDescriptor>()
                    .Select(key => key
                        .Components
                        .Select(component => new[]
                        {
                            component.Index,
                            component.Path.ToArray(),
                            GraphCompiledModelBindings.TypeToken(component.ClrType),
                            component.Property?.EntityName,
                            component.Property?.Name,
                            component.Literal is { } literal
                                ? ScalarStamp(literal.Value)
                                : null,
                        })
                        .ToArray())
                    .ToArray(),
            });

        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    private static object? ScalarStamp(
        object? value
    ) => value switch
    {
        null or string or bool or byte or sbyte or short or ushort or int or uint or long or ulong or decimal => value,
        DateTime time => new object?[] { time.Ticks, (int)time.Kind },
        DateTimeOffset time => new object?[] { time.Ticks, time.Offset.Ticks },
        TimeSpan time => time.Ticks,
        Guid guid => guid.ToString("D"),
        Enum enumeration => enumeration.ToString("D"),
        byte[] bytes => Convert.ToBase64String(bytes),
        _ => new object?[] { GraphCompiledModelBindings.TypeToken(value.GetType()), RuntimeHelpers.GetHashCode(value) },
    };
}
