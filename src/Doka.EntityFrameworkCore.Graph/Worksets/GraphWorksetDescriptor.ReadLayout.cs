namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphWorksetDescriptor
{
    /// <summary>Binds the complete physical locator and consumed local or incoming principal origins.</summary>
    internal static IReadOnlyList<AddressField> AddressFields(
        GraphModelDescriptor definition,
        GraphSourceDescriptor source
    ) => BindAddressFields(definition, source, complete: true, null);

    internal static IReadOnlyList<AddressField> NativeReadFields(
        GraphModelDescriptor definition,
        GraphSourceDescriptor source
    ) => BindAddressFields(
        definition,
        source,
        complete: true,
        null,
        includeDeclaredData: true);

    internal static IReadOnlyList<(IConventionProperty Origin, string Alias)> NativeReadLayout(
        GraphBoundDefinition definition,
        GraphBoundSource source
    ) => WithDeclaredData(
        AddressLayout(definition, source),
        definition
            .Sources
            .Where(candidate => ReferenceEquals(candidate.EntityType, source.EntityType))
            .SelectMany(candidate => candidate.Roles)
            .Where(role => role.Kind is GraphRoleKind.DataAssignment)
            .SelectMany(role => role.Properties));

    private static ReadOnlyCollection<(IProperty Origin, string Alias)> NativeReadLayout(
        GraphModelDescriptor definition,
        GraphSourceDescriptor source
    ) => WithDeclaredData(
        AddressLayout(definition, source),
        definition
            .Sources
            .Where(candidate => ReferenceEquals(candidate.Metadata, source.Metadata))
            .SelectMany(candidate => candidate.Roles)
            .Where(role => role.Kind is GraphRoleKind.DataAssignment)
            .SelectMany(role => role.Properties)
            .Select(property => property.Metadata));

    private static ReadOnlyCollection<(TProperty Origin, string Alias)> WithDeclaredData<TProperty>(
        IReadOnlyList<(TProperty Origin, string Alias)> address,
        IEnumerable<TProperty> data
    )
        where TProperty : class, IReadOnlyProperty
    {
        var result = address.ToList();
        var existing = address
            .Select(field => field.Origin)
            .ToHashSet(ReferenceEqualityComparer.Instance);

        var additional = data
            .Where(property => !existing.Contains(property))
            .Distinct()
            .OrderBy(property => property.Name, StringComparer.Ordinal)
            .ToArray();

        // WHY: Assign each additional native field the alias derived from its exact position.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < additional.Length; index++)
        {
            result.Add((additional[index], "D" + index.ToString(CultureInfo.InvariantCulture)));
        }

        return result.AsReadOnly();
    }

    /// <summary>Describes one declared principal occurrence without granting a read or owning storage.</summary>
    internal static GraphObservedRelationLayout ObservedLayout(
        GraphModelDescriptor definition,
        GraphSourceDescriptor dependentSource,
        GraphKeyDescriptor endpoint
    ) => GraphObservedRelationLayout.Bind(definition, dependentSource, endpoint);

    /// <summary>Describes a real admitted child and its exact declared owner without principal-read fiction.</summary>
    internal static GraphObservedRelationLayout AdmittedLayout(
        GraphModelDescriptor definition,
        GraphSourceDescriptor source,
        GraphRoleDescriptor ownerRole
    ) => GraphObservedRelationLayout.Admitted(definition, source, ownerRole);

    internal IEntityType RequireAddressCarrier(
        GraphSourceDescriptor source
    )
    {
        var entity = Query(AddressEntityName(source.Metadata.Name));
        RequireOperational(entity, "Sequence", typeof(long));

        return entity;
    }

    /// <summary>Reuses the existing qualified Node allocator mappings without adding model fields.</summary>
    internal (IProperty OperationId, IProperty Sequence) ObservedOperationalFields()
    {
        var row = Query(NodeEntityName);
        RequireOperational(row, "OperationId", typeof(Guid));
        RequireOperational(row, "Sequence", typeof(long));

        return (row.FindProperty("OperationId")!, row.FindProperty("Sequence")!);
    }
}
