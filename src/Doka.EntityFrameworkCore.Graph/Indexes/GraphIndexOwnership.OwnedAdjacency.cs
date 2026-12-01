namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphIndexOwnership
{
    internal sealed class OwnedAdjacency
    {
        private string? _snapshot;

        internal OwnedAdjacency(
            IConventionEntityType entity,
            string definition,
            GraphAdjacencyTableRole role
        )
        {
            Entity = entity;
            Definition = definition;
            Role = role;
        }

        internal IConventionEntityType Entity { get; }
        internal string Definition { get; }
        internal GraphAdjacencyTableRole Role { get; }
        internal bool HasSnapshot => _snapshot is not null;

        // WHY: Graph-required FKs may promote their private entity beyond Convention. The sealed
        // snapshot includes that source so later Host promotion still revokes ownership without schema drift.
        internal bool IsUnchanged => ReferenceEquals(Entity.Model.FindEntityType(Entity.Name), Entity)
            && _snapshot is not null
            && _snapshot == Snapshot();

        internal void Seal() => _snapshot = Snapshot();

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private string Snapshot()
        {
            // WHY: This temporary ownership snapshot is never a persisted storage shape or key identity.
            var data = new object?[]
            {
                Entity.GetConfigurationSource(),
                Entity.GetTableName(),
                Entity.GetSchema(),
                Entity.GetTableNameConfigurationSource(),
                Entity.GetSchemaConfigurationSource(),
                Entity
                    .GetAnnotations()
                    .Where(annotation => annotation.Value is not CoreTypeMapping)
                    .OrderBy(annotation => annotation.Name, StringComparer.Ordinal)
                    .Select(annotation => new[]
                    {
                        annotation.Name, annotation.GetConfigurationSource(), Stamp(annotation.Value),
                    })
                    .ToArray(),
                Entity
                    .GetProperties()
                    .OrderBy(property => property.Name, StringComparer.Ordinal)
                    .Select(property => new object?[]
                    {
                        property.Name,
                        property.ClrType.FullName,
                        property.IsNullable,
                        property.ValueGenerated,
                        property.GetConfigurationSource(),
                        property.GetColumnName(),
                        property
                            .GetAnnotations()
                            .Where(annotation => annotation.Value is not CoreTypeMapping)
                            .OrderBy(annotation => annotation.Name, StringComparer.Ordinal)
                            .Select(annotation => new[]
                            {
                                annotation.Name, annotation.GetConfigurationSource(), Stamp(annotation.Value),
                            })
                            .ToArray(),
                    })
                    .ToArray(),
                Entity
                    .GetKeys()
                    .Select(key => new object?[]
                    {
                        key.GetName(),
                        key.IsPrimaryKey(),
                        string.Join("\0", key.Properties.Select(property => property.Name)),
                        key.GetConfigurationSource(),
                    })
                    .ToArray(),
                Entity
                    .GetIndexes()
                    .Select(index => new object?[]
                    {
                        index.Name,
                        index.IsUnique,
                        string.Join("\0", index.Properties.Select(property => property.Name)),
                        index.GetConfigurationSource(),
                    })
                    .ToArray(),
                Entity
                    .GetForeignKeys()
                    .Select(key => new object?[]
                    {
                        key.PrincipalEntityType.Name,
                        string.Join("\0", key.Properties.Select(property => property.Name)),
                        string.Join("\0", key.PrincipalKey.Properties.Select(property => property.Name)),
                        key.DeleteBehavior,
                        key.GetConfigurationSource(),
                        key.GetDeleteBehaviorConfigurationSource(),
                    })
                    .ToArray(),
                Entity
                    .GetCheckConstraints()
                    .Select(check =>
                        new object?[] { check.ModelName, check.Name, check.Sql, check.GetConfigurationSource() })
                    .ToArray(),
            };

            return JsonSerializer.Serialize(data);
        }

        // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
        // object.
        private static object? Stamp(
            object? value
        ) => value switch
        {
            null
                or string
                or bool
                or byte
                or sbyte
                or short
                or ushort
                or int
                or uint
                or long
                or ulong
                or decimal => value,
            Enum enumeration => enumeration.ToString("D"),
            Type type => GraphCompiledModelBindings.TypeToken(type),
            Array array => array
                .Cast<object?>()
                .Select(Stamp)
                .ToArray(),
            _ => new object?[]
            {
                GraphCompiledModelBindings.TypeToken(value.GetType()), RuntimeHelpers.GetHashCode(value),
            },
        };
    }
}
