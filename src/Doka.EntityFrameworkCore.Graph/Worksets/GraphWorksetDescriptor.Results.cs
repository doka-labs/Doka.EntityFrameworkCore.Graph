namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphWorksetDescriptor
{
    internal string ResultStorageEntityName(
        string role
    ) => Prefix + ":Result" + role;

    internal static IEnumerable<IConventionEntityType> InstalledResultEntitiesFor(
        GraphBoundDefinition definition
    )
    {
        if (definition.Declaration.Workset is null)
        {
            return [];
        }

        var model = definition.Sources[0].EntityType.Model;
        var prefix = Name(definition.Identity);

        return ResultRoles.Select(role => model.FindEntityType(prefix + ":Result" + role)
            ?? throw Invalid("An explicitly installed operation-result role is absent."));
    }

    internal static IEnumerable<IConventionEntityType> InstalledResultStorageEntitiesFor(
        GraphBoundDefinition definition
    ) => definition.Declaration.Workset is null
        ? []
        : InstalledResultEntitiesFor(definition)
            .Prepend(
                definition
                    .Sources[0]
                    .EntityType
                    .Model
                    .FindEntityType(
                        Name(definition.Identity) + ":Owner")
                ?? throw Invalid("Installed operation results require their actual owner metadata."));

    /// <summary>Requires the finite query-only result layout and the original native coordinate mappings.</summary>
    internal IEntityType RequireResult(
        GraphModelDescriptor definition
    )
    {
        var row = Query(ResultEntityName);
        RequireOperational(row, "Sequence", typeof(long));
        RequireOperational(row, "Direct", typeof(int));
        RequireResultOperational(row, "Kind", typeof(EdgeKind));
        RequireOperational(row, "EffectOperation", typeof(long));
        RequireResultOperational(row, "EffectKind", typeof(GraphDirectEdgeChangeKind));
        var node = definition.Sources.First(source => source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
            .Key!;

        var names = new HashSet<string>(StringComparer.Ordinal)
        {
            "Sequence",
            "Direct",
            "Kind",
            "EffectOperation",
            "EffectKind",
        };

        var graph = definition.Sources.FirstOrDefault(source => source.GraphKey is not null)
            ?.GraphKey;

        if (graph is not null)
        {
            ResultComponents(row, "G", graph, names);
        }

        foreach (var prefix in new[] { "O", "K", "S", "T" })
        {
            ResultComponents(row, prefix, node, names);
        }

        if (definition.Sources.FirstOrDefault(source => source.Kind is GraphSourceKind.Edge)
                ?.Key is { } edge)
        {
            ResultComponents(row, "E", edge, names);
        }

        if (!names.SetEquals(
            row
                .GetProperties()
                .Select(property => property.Name)))
        {
            throw Invalid("The operation-result carrier differs from its finite declared coordinate inventory.");
        }

        return row;
    }

    private static void RequireResultOperational(
        IEntityType entity,
        string name,
        Type type
    )
    {
        RequireProperty(entity, name, type);
        var property = entity.FindProperty(name)!;
        var provider = Enum.GetUnderlyingType(type);
        var converter = property.GetValueConverter()
            ?? property.GetRelationalTypeMapping()
                .Converter;

        if (property.FindAnnotation(OperationalAnnotationName)
                ?.Value is not true
            || (property.GetProviderClrType() is { } declared && declared != provider)
            || converter?.GetType() != typeof(EnumToNumberConverter<,>).MakeGenericType(type, provider))
        {
            throw Invalid("An operation-result protocol enum lost its declared native numeric representation.");
        }
    }

    private static void ResultComponents(
        IEntityType row,
        string prefix,
        GraphKeyDescriptor key,
        HashSet<string> names
    )
    {
        for (var index = 0; index < key.Components.Count; index++)
        {
            var component = key.Components[index];
            var name = prefix + index.ToString(CultureInfo.InvariantCulture);
            names.Add(name);
            var property = row.FindProperty(name)
                ?? throw Invalid("A required operation-result coordinate is absent.");

            var type = component.ClrType.IsValueType && Nullable.GetUnderlyingType(component.ClrType) is null
                ? typeof(Nullable<>).MakeGenericType(component.ClrType)
                : component.ClrType;

            if (property.ClrType != type
                || !property.IsNullable
                || property.GetColumnName() != name)
            {
                throw Invalid("An operation-result coordinate changed its type, nullable slot or native alias.");
            }

            ValidateNativeMapping(
                property,
                component.NativeMapping
                ?? throw Invalid("An operation-result coordinate has no qualified source mapping."),
                property.GetRelationalTypeMapping());
        }
    }
}
