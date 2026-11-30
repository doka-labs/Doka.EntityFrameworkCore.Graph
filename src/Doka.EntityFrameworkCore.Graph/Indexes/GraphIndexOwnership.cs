namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Tracks reference ownership only for the lifetime of a mutable model.</summary>
internal static class GraphIndexOwnership
{
    [UsedImplicitly]
    private static readonly ConditionalWeakTable<IConventionModel, Ownership> s_models = new();

    internal static Ownership For(
        IConventionModel model
    ) => s_models.GetValue(model, _ => new Ownership());

    internal static void Release(
        IModel model
    )
    {
        if (model is IConventionModel source)
        {
            s_models.Remove(source);
        }
    }

    internal static IEnumerable<IConventionEntityType> ProofEntities(
        GraphBoundDefinition definition
    )
    {
        if ((definition.Sources.Count == 0
                ? null
                : definition.Sources[0].EntityType.Model) is not { } model)
        {
            return [];
        }

        var names = definition
            .Sources
            .Where(source => source.PrivateProofs is not null)
            .Select(source => GraphConstraintReconciler.ProofEntityName(definition.Identity, source.Path));

        if (definition.PrivateInstanceProofs is not null)
        {
            names = names.Append(GraphConstraintReconciler.ProofEntityName(definition.Identity, null));
        }

        return names
            .Select(model.FindEntityType)
            .OfType<IConventionEntityType>()
            .ToArray();
    }

    internal static string CreateName(
        string prefix,
        IConventionEntityType entity,
        IReadOnlyList<IConventionProperty> properties,
        IReadOnlyList<bool>? descending = null
    )
    {
        var tables = entity
            .GetMappingFragments(StoreObjectType.Table)
            .Select(fragment => fragment.StoreObject);

        if (StoreObjectIdentifier.Create(entity, StoreObjectType.Table) is { } primary)
        {
            tables = tables.Prepend(primary);
        }

        var physical = tables
            .Where(table => properties.All(property => property.GetColumnName(table) is not null))
            .OrderBy(table => table.Schema, StringComparer.Ordinal)
            .ThenBy(table => table.Name, StringComparer.Ordinal)
            .Select(table => string.Join(
                "\0",
                new[] { table.Schema, table.Name }
                    .Concat(properties.Select(property => property.GetColumnName(table)))));

        var identity = string.Join(
            "\0",
            new[] { entity.Name }
                .Concat(properties.Select(property => property.Name))
                .Concat(physical)
                .Append(
                    descending is null
                        ? string.Empty
                        : string.Concat(
                            descending.Select(value => value
                                ? 'D'
                                : 'A'))));

        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));

        // WHY: This hash names a schema object; native graph address values remain independent mapped columns.
        return string.Concat(prefix.AsSpan(), digest.AsSpan(0, 24));
    }

    internal static string KeyFactName(
        IConventionEntityType entity,
        IConventionKey key
    ) => StoreObjectIdentifier.Create(entity, StoreObjectType.Table) is { } table
        ? key.GetName(table) ?? key.GetName() ?? string.Empty
        : key.GetName() ?? string.Empty;

    internal static string IndexFactName(
        IConventionEntityType entity,
        IConventionIndex index
    ) => index.Name
        ?? (StoreObjectIdentifier.Create(entity, StoreObjectType.Table) is { } table
            ? index.GetDatabaseName(table) ?? index.GetDatabaseName() ?? string.Empty
            : index.GetDatabaseName() ?? string.Empty);

    private static AnnotationState[] Capture(
        IEnumerable<IConventionAnnotation> annotations
    ) => annotations
        .Select(annotation => new AnnotationState(
            annotation.Name,
            annotation.Value is Array array
                ? array.Clone()
                : annotation.Value,
            annotation.GetConfigurationSource()))

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static bool Matches(
        IEnumerable<IConventionAnnotation> annotations,
        IReadOnlyList<AnnotationState> expected
    )
    {
        var current = annotations.ToArray();

        return current.Length == expected.Count
            && current.All(annotation =>
                annotation.GetConfigurationSource() == ConfigurationSource.Convention
                && expected.Any(saved => StringComparer.Ordinal.Equals(saved.Name, annotation.Name)
                    && saved.Source == annotation.GetConfigurationSource()
                    && EqualValue(saved.Value, annotation.Value)));
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static bool EqualValue(
        object? first,
        object? second
    ) => (first, second) switch
    {
        (null, null) => true,
        (Array left, Array right) => left.Length == right.Length
            && left
                .Cast<object?>()
                .Zip(right.Cast<object?>())
                .All(pair => EqualValue(pair.First, pair.Second)),
        (string or bool or int or long or Enum or Type, _) => Equals(first, second),
        _ => false,
    };

    private static bool EqualSequence(
        IReadOnlyList<bool>? first,
        IReadOnlyList<bool>? second
    ) => first is null
        ? second is null
        : second is not null && first.SequenceEqual(second);

    internal sealed class Ownership
    {
        internal List<OwnedIndex> Indexes { get; } = [];
        internal List<OwnedKey> Keys { get; } = [];
        internal List<OwnedForeignKey> ForeignKeys { get; } = [];
        internal List<OwnedProof> Proofs { get; } = [];
        internal List<OwnedAdjacency> AdjacencyEntities { get; } = [];
        internal List<OwnedAdjacencyCheck> AdjacencyChecks { get; } = [];
    }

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

    internal sealed class OwnedAdjacencyCheck
    {
        private readonly string? _name;
        private readonly ConfigurationSource _source;
        private readonly string _sql;

        internal OwnedAdjacencyCheck(
            IConventionCheckConstraint check,
            string definition
        )
        {
            Check = check;
            Definition = definition;
            _sql = check.Sql;
            _name = check.Name;
            _source = check.GetConfigurationSource();
        }

        internal IConventionCheckConstraint Check { get; }
        internal string Definition { get; }

        internal bool IsUnchanged => Check.EntityType.FindCheckConstraint(Check.ModelName) == Check
            && Check.Sql == _sql
            && Check.Name == _name
            && Check.GetConfigurationSource() == _source
            && Check.GetNameConfigurationSource() is null or ConfigurationSource.Convention
            && !Check
                .GetAnnotations()
                .Any();
    }

    internal sealed class OwnedIndex
    {
        internal OwnedIndex(
            IConventionIndex index,
            string definition
        )
        {
            Index = index;

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            Properties = index.Properties.ToArray();
            Unique = index.IsUnique;
            Descending = index.IsDescending?.ToArray();
            Annotations = Capture(index.GetAnnotations());
            Definitions.Add(definition);
        }

        internal IConventionIndex Index { get; }
        private IConventionProperty[] Properties { get; }
        private bool Unique { get; }
        private bool[]? Descending { get; }
        private AnnotationState[] Annotations { get; }
        internal HashSet<string> Definitions { get; } = new(StringComparer.Ordinal);

        internal bool IsUnchanged => Index.IsInModel
            && Index.GetConfigurationSource() == ConfigurationSource.Convention
            && Index.GetIsUniqueConfigurationSource() is null or ConfigurationSource.Convention
            && Index.GetIsDescendingConfigurationSource() is null or ConfigurationSource.Convention
            && Index.Properties.SequenceEqual(Properties)
            && Index.IsUnique == Unique
            && EqualSequence(Index.IsDescending, Descending)
            && Matches(Index.GetAnnotations(), Annotations);
    }

    internal sealed class OwnedKey
    {
        internal OwnedKey(
            IConventionKey key,
            string definition
        )
        {
            Key = key;
            Source = key.GetConfigurationSource();

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            Properties = key.Properties.ToArray();
            Annotations = Capture(key.GetAnnotations());
            Definitions.Add(definition);
        }

        internal IConventionKey Key { get; }
        private ConfigurationSource Source { get; }
        private IConventionProperty[] Properties { get; }
        private AnnotationState[] Annotations { get; }
        internal HashSet<string> Definitions { get; } = new(StringComparer.Ordinal);

        internal bool IsUnchanged => Key.IsInModel
            && Key.GetConfigurationSource() == Source
            && Key.Properties.SequenceEqual(Properties)
            && Matches(Key.GetAnnotations(), Annotations);
    }

    internal sealed class OwnedForeignKey
    {
        internal OwnedForeignKey(
            IConventionForeignKey key,
            string definition
        )
        {
            Key = key;
            Source = key.GetConfigurationSource();

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            Properties = key.Properties.ToArray();
            PrincipalKey = key.PrincipalKey;
            DeleteBehavior = key.DeleteBehavior;
            DeleteSource = key.GetDeleteBehaviorConfigurationSource();
            PropertiesSource = key.GetPropertiesConfigurationSource();
            PrincipalKeySource = key.GetPrincipalKeyConfigurationSource();
            Annotations = Capture(key.GetAnnotations());
            Definitions.Add(definition);
        }

        internal IConventionForeignKey Key { get; }
        private ConfigurationSource Source { get; }
        private IConventionProperty[] Properties { get; }
        private IConventionKey PrincipalKey { get; }
        private DeleteBehavior DeleteBehavior { get; }
        private ConfigurationSource? DeleteSource { get; }
        private ConfigurationSource? PropertiesSource { get; }
        private ConfigurationSource? PrincipalKeySource { get; }
        private AnnotationState[] Annotations { get; }
        internal HashSet<string> Definitions { get; } = new(StringComparer.Ordinal);

        internal bool IsUnchanged => Key.IsInModel
            && Key.GetConfigurationSource() == Source
            && Key.GetDeleteBehaviorConfigurationSource() == DeleteSource
            && Key.GetPropertiesConfigurationSource() == PropertiesSource
            && Key.GetPrincipalKeyConfigurationSource() == PrincipalKeySource
            && Key.Properties.SequenceEqual(Properties)
            && Key.PrincipalKey == PrincipalKey
            && Key.DeleteBehavior == DeleteBehavior
            && Matches(Key.GetAnnotations(), Annotations);
    }

    internal sealed record OwnedProof(
        string Definition,
        string Path,
        IConventionEntityType Entity
    );

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private sealed record AnnotationState(
        string Name,
        object? Value,
        ConfigurationSource Source
    );
}
