namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Names migration-managed storage for one exact purpose without granting native access.</summary>
internal sealed class GraphInstalledObservedLayout
{
    private GraphInstalledObservedLayout(
        GraphObservedRelationLayout observed,
        IEntityType owner,
        IEntityType rows,
        IReadOnlyList<IProperty> fields,
        IIndex sourceIndex,
        IIndex? principalIndex,
        IIndex? canonicalIndex
    )
    {
        Observed = observed;
        Owner = owner;
        Rows = rows;
        StoredFields = fields;
        SourceIndex = sourceIndex;
        PrincipalIndex = principalIndex;
        CanonicalIndex = canonicalIndex;
    }

    /// <summary>Gets the original source/purpose and query-carrier authority.</summary>
    internal GraphObservedRelationLayout Observed { get; }

    /// <summary>Gets the mapped operation owner, without a claim or lease.</summary>
    internal IEntityType Owner { get; }

    /// <summary>Gets mapped rows shared by distinct operations of this exact source layout.</summary>
    internal IEntityType Rows { get; }

    /// <summary>Gets the owner field used by the real claim boundary.</summary>
    internal IProperty OwnerOperationId => Owner.FindProperty("OperationId")!;

    /// <summary>Gets the required operation residual for every row query and mutation.</summary>
    internal IProperty RowOperationId => Rows.FindProperty("OperationId")!;

    /// <summary>Gets the monotone sequence component of the operation-scoped row identity.</summary>
    internal IProperty RowSequence => Rows.FindProperty("Sequence")!;

    /// <summary>Gets stored source fields in exactly the existing observed-layout field ordinals.</summary>
    internal IReadOnlyList<IProperty> StoredFields { get; }

    /// <summary>Gets the complete nonunique physical source-key lookup.</summary>
    internal IIndex SourceIndex { get; }

    /// <summary>Gets the exact incoming principal-key lookup for this purpose.</summary>
    internal IIndex? PrincipalIndex { get; }

    /// <summary>Gets the full mapped canonical lookup; an all-literal key needs only the operation range.</summary>
    internal IIndex? CanonicalIndex { get; }

    internal static GraphInstalledObservedLayout Bind(
        GraphWorksetDescriptor workset,
        IReadOnlyList<GraphSourceDescriptor> sources,
        GraphObservedRelationLayout observed
    )
    {
        observed.RequireWorkset(workset);

        if (!workset.IsInstalled
            || sources.All(source => !ReferenceEquals(source, observed.Source)))
        {
            throw Invalid("Installed observed storage requires its actual installed definition and purpose.");
        }

        var owner = workset.Model.FindEntityType(workset.ObservedOwnerEntityName)
            ?? throw Invalid("The installed observed owner is missing; regenerate and migrate the model.");

        var rows = workset.Model.FindEntityType(workset.ObservedEntityName(observed.Source.Path))
            ?? throw Invalid("The installed observed source row is missing; regenerate and migrate the model.");

        RequireEntity(workset, owner, 1);
        RequireEntity(workset, rows, observed.Fields.Count + 2);
        RequireOperational(owner, "OperationId", typeof(Guid));
        RequireOperational(rows, "OperationId", typeof(Guid));
        RequireOperational(rows, "Sequence", typeof(long));
        GraphWorksetDescriptor.ValidateCopiedField(observed.OperationId, owner.FindProperty("OperationId")!, null);
        GraphWorksetDescriptor.ValidateCopiedField(observed.OperationId, rows.FindProperty("OperationId")!, null);
        GraphWorksetDescriptor.ValidateCopiedField(observed.Sequence, rows.FindProperty("Sequence")!, null);
        RequireKey(owner, ["OperationId"]);
        RequireKey(rows, ["OperationId", "Sequence"]);

        RequireOwnerRelationship(owner, rows);
        var stored = BindStoredFields(observed, rows);

        var tuples = Tuples(
            sources,
            observed.Source,
            observed
                .Fields
                .Select(field =>
                    (field.Origin, field.Carrier.Name))
                .ToArray());

        if (rows
                .GetIndexes()
                .Count()
            != tuples.Count
            || tuples.Any(tuple =>
                rows.FindIndex(
                    tuple
                        .Select(name => rows.FindProperty(name)!)
                        .ToArray()) is not { IsUnique: false }))
        {
            throw Invalid("Installed observed lookups require every exact nonunique full source tuple.");
        }

        var fields = Array.AsReadOnly(stored);

        return new GraphInstalledObservedLayout(
            observed,
            owner,
            rows,
            fields,
            Index(observed.PrimaryKey)!,
            Index(observed.PrincipalKey),
            Index(observed.CanonicalKey));

        IIndex? Index(
            IReadOnlyList<int> ordinals
        ) => ordinals.Count == 0
            ? null
            : rows.FindIndex(
                ordinals
                    .Select(index => stored[index])
                    .Distinct()
                    .ToArray())
            ?? throw Invalid("An installed observed purpose lost its complete native lookup tuple.");
    }

    private static void RequireOwnerRelationship(
        IEntityType owner,
        IEntityType rows
    )
    {
        if (owner
                .GetForeignKeys()
                .Any()
            || owner
                .GetIndexes()
                .Any()
            || rows
                .GetForeignKeys()
                .Count()
            != 1
            || rows
                .GetForeignKeys()
                .Single() is not { } foreign
            || !ReferenceEquals(foreign.PrincipalEntityType, owner)
            || !foreign.IsRequired
            || foreign.IsUnique
            || foreign.DeleteBehavior is not DeleteBehavior.Cascade
            || !foreign
                .Properties
                .Select(property => property.Name)
                .SequenceEqual(["OperationId"])
            || !foreign
                .PrincipalKey
                .Properties
                .Select(property => property.Name)
                .SequenceEqual(["OperationId"]))
        {
            throw Invalid("The installed observed owner relationship differs from its operation-only contract.");
        }
    }

    private static IProperty[] BindStoredFields(
        GraphObservedRelationLayout observed,
        IEntityType rows
    )
    {
        var stored = new IProperty[observed.Fields.Count];

        for (var index = 0; index < stored.Length; index++)
        {
            var expected = observed.Fields[index].Carrier;
            var actual = rows.FindProperty(expected.Name)
                ?? throw Invalid("An installed observed field lost its exact source alias.");

            GraphWorksetDescriptor.ValidateCopiedField(expected, actual, null);
            stored[index] = actual;
        }

        return stored;
    }

    /// <summary>Selects only real declared principal occurrences consumed by navigation and owner roles.</summary>
    internal static IReadOnlyList<GraphBoundSource> Sources(
        GraphBoundDefinition definition
    ) => definition
        .Sources
        .Where(source => GraphSourceScope.RequiresOwnerImage(definition, source)
            || (source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode
                && definition
                    .Sources
                    .SelectMany(GraphWorksetDescriptor.KeySlots)
                    .Any(item =>
                        item.Key.Navigation is not null && ReferenceEquals(item.Key.PrincipalSource, source))))
        .OrderBy(source => source.Path, StringComparer.Ordinal)
        .ToArray();

    internal static IReadOnlyList<GraphSourceDescriptor> Sources(
        GraphModelDescriptor definition
    ) => definition
        .Sources
        .Where(source => GraphSourceScope.RequiresOwnerImage(definition, source)
            || (source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode
                && definition
                    .Sources
                    .SelectMany(GraphWorksetDescriptor.KeySlots)
                    .Any(item =>
                        item.Key.NavigationName is not null
                        && item.Key.PrincipalSourcePath == source.Path
                        && item.Key.PrincipalEntityName == source.Metadata.Name)))
        .OrderBy(source => source.Path, StringComparer.Ordinal)
        .ToArray();

    internal static ReadOnlyCollection<IReadOnlyList<string>> Tuples(
        GraphBoundDefinition definition,
        GraphBoundSource source,
        IReadOnlyList<(IConventionProperty Origin, string Alias)> fields
    )
    {
        if (GraphSourceScope.IsAuxiliary(source.Kind))
        {
            return Tuples(
                fields,
                source.EntityType.FindPrimaryKey()
                    ?.Properties
                ?? [],
                [],
                []);
        }

        return Tuples(
            fields,
            source.EntityType.FindPrimaryKey()
                ?.Properties
            ?? [],
            definition
                .Sources
                .SelectMany(GraphWorksetDescriptor.KeySlots)
                .Where(item =>
                    item.Key.Navigation is not null && ReferenceEquals(item.Key.PrincipalSource, source))
                .Select(item => item.Key.PrincipalKey ?? []),
            source
                .Key
                ?.Components
                .Where(component => component.Property is not null)
                .Select(component => component.Property!)
            ?? []);
    }

    private static ReadOnlyCollection<IReadOnlyList<string>> Tuples(
        IReadOnlyList<GraphSourceDescriptor> sources,
        GraphSourceDescriptor source,
        IReadOnlyList<(IProperty Origin, string Alias)> fields
    )
    {
        if (GraphSourceScope.IsAuxiliary(source.Kind))
        {
            return Tuples(
                fields,
                source.Metadata.FindPrimaryKey()
                    ?.Properties
                ?? [],
                [],
                []);
        }

        return Tuples(
            fields,
            source.Metadata.FindPrimaryKey()
                ?.Properties
            ?? [],
            sources
                .SelectMany(GraphWorksetDescriptor.KeySlots)
                .Where(item => item.Key.NavigationName is not null
                    && item.Key.PrincipalSourcePath == source.Path
                    && item.Key.PrincipalEntityName == source.Metadata.Name)
                .Select(item => (IReadOnlyList<IProperty>)item
                    .Key
                    .PrincipalKey
                    .Select(property => property.Metadata)
                    .ToArray()),
            source
                .Key
                ?.Components
                .Where(component => component.Property is not null)
                .Select(component => component.Property!.Metadata)
            ?? []);
    }

    private static ReadOnlyCollection<IReadOnlyList<string>> Tuples<TProperty>(
        IReadOnlyList<(TProperty Origin, string Alias)> fields,
        IReadOnlyList<TProperty> primary,
        IEnumerable<IReadOnlyList<TProperty>> incoming,
        IEnumerable<TProperty> canonical
    )
        where TProperty : class
    {
        var aliases = new Dictionary<TProperty, string>(ReferenceEqualityComparer.Instance);

        for (var index = 0; index < fields.Count; index++)
        {
            aliases.Add(fields[index].Origin, fields[index].Alias);
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        List<IReadOnlyList<string>> result = [];
        Add(primary);

        foreach (var tuple in incoming)
        {
            Add(tuple);
        }

        Add(canonical);

        return result.AsReadOnly();

        void Add(
            IEnumerable<TProperty> tuple
        )
        {
            var names = tuple
                .Distinct<TProperty>(ReferenceEqualityComparer.Instance)
                .Select(property =>
                    aliases.TryGetValue(property, out var alias)
                        ? alias
                        : throw Invalid("An installed lookup lost its exact source field authority."))
                .ToArray();

            if (names.Length > 0
                && seen.Add(string.Join("\0", names)))
            {
                result.Add(Array.AsReadOnly(names));
            }
        }
    }

    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    private static void RequireEntity(
        GraphWorksetDescriptor workset,
        IEntityType entity,
        int count
    )
    {
        if (entity.ClrType != typeof(Dictionary<string, object>)
            || entity.GetTableName() is null
            || entity.GetViewName() is not null
            || entity.BaseType is not null
            || entity
                .GetProperties()
                .Count()
            != count
            || entity.FindAnnotation(GraphWorksetDescriptor.AnnotationName)
                ?.Value is not true
            || entity.GetDeclaredQueryFilters()
                .Count
            != 0
            || entity
                .GetProperties()
                .Any(property => property.ValueGenerated is not ValueGenerated.Never
                    || property.FindAnnotation("Relational:ComputedColumnSql")
                        ?.Value is not null
                    || property.FindAnnotation("Relational:DefaultValue") is not null))
        {
            throw Invalid("Installed observed storage acquired an incompatible shape, filter or value producer.");
        }

        // WHY: Validate each mapped property against its retained native staging-default contract.
        // ReSharper disable once LoopCanBeConvertedToQuery
        foreach (var property in entity.GetProperties())
        {
            var expected = workset.ExpectedStagingDefault(property);
            var actual = property.FindAnnotation("Relational:DefaultValueSql")
                ?.Value as string;

            // WHY: EF may omit design-only default SQL at runtime. The provider's retained
            // fact remains expected metadata; only fresh native qualification grants its use.
            if ((entity.Model is not RuntimeModel || actual is not null)
                && actual != expected)
            {
                throw Invalid("An installed observed field differs from its exact provider staging default.");
            }
        }
    }

    private static void RequireOperational(
        IEntityType entity,
        string name,
        Type type
    )
    {
        GraphWorksetDescriptor.RequireOperational(entity, name, type);

        if (entity.FindProperty(name)!.GetColumnName() != name)
        {
            throw Invalid("An installed observed operational field lost its exact native alias.");
        }
    }

    private static void RequireKey(
        IEntityType entity,
        IReadOnlyList<string> names
    )
    {
        if (entity
                .GetKeys()
                .Count()
            != 1
            || entity.FindPrimaryKey() is not { } key
            || !key
                .Properties
                .Select(property => property.Name)
                .SequenceEqual(names))
        {
            throw Invalid("Installed observed identity must retain operation and sequence without source uniqueness.");
        }
    }

    private static GraphMappingException Invalid(
        string message
    ) => new(GraphMappingFailureReason.InvalidManifest, message);
}
