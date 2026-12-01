namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphWorksetModelConvention
{
    /// <summary>Declares the installed owner and its operation-scoped visited and frontier rows.</summary>
    private static void ApplyInstalledRows(
        IConventionModel model,
        string prefix,
        GraphWorksetDeclaration installed,
        GraphBoundKey? graph,
        GraphBoundKey key
    )
    {
        var scope = graph
                ?.Components
                .Select((_, index) => "G" + index.ToString(CultureInfo.InvariantCulture))
                .ToArray()
            ?? [];

        var ownerKey = scope
            .Prepend("OperationId")
            .ToArray();

        var owner = Row(model, prefix + ":Owner");
        Operational(owner, "OperationId", typeof(Guid));
        CopyComponents(owner, "G", graph?.Components ?? []);
        owner.SetTableName(installed.TablePrefix + "Owner");
        owner.SetSchema(installed.Schema);
        var ownerProperties = Properties(owner, ownerKey);
        var principal = owner.FindPrimaryKey()
            ?? owner.SetPrimaryKey(ownerProperties)
            ?? throw Conflict("Another convention rejected the installed workset owner key.");

        var identity = ownerKey
            .Concat(
                key.Components.Select((_, index) =>
                    "K" + index.ToString(CultureInfo.InvariantCulture)))
            .ToArray();

        foreach (var role in new[] { "Visited", "Current", "Next" })
        {
            var row = Row(model, prefix + ":" + role);
            Components(row, graph, key);
            row.SetTableName(installed.TablePrefix + role);
            row.SetSchema(installed.Schema);
            var identityProperties = Properties(row, identity);
            _ = row.FindPrimaryKey()
                ?? row.SetPrimaryKey(identityProperties)
                ?? throw Conflict("Another convention rejected a complete installed workset identity.");

            var sequence = Properties(
                row,
                ownerKey
                    .Append("Sequence")
                    .ToArray());

            var index = row.FindIndex(sequence)
                ?? row.AddIndex(sequence)
                ?? throw Conflict("Another convention rejected stable installed frontier continuation.");

            index.SetIsUnique(true);
            var dependent = Properties(row, ownerKey);
            var relationship = row.FindForeignKey(dependent, principal, owner)
                ?? row.AddForeignKey(dependent, principal, owner, setComponentConfigurationSource: true)
                ?? throw Conflict("Another convention rejected installed operation ownership.");

            relationship.SetDeleteBehavior(DeleteBehavior.Cascade);
            relationship.SetIsRequired(true);
        }
    }

    private static void ApplyInstalledResults(
        IConventionModel model,
        GraphBoundDefinition definition,
        GraphWorksetDeclaration installed
    )
    {
        var prefix = GraphWorksetDescriptor.Name(definition.Identity);

        if (model.FindEntityType(prefix + ":Owner") is not { } owner
            || model.FindEntityType(prefix + ":Result") is not { } query)
        {
            return;
        }

        var scope = owner.FindPrimaryKey()!.Properties;

        // WHY: Declare each indexed result role before copying its operational and scalar query fields.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var roleIndex = 0; roleIndex < GraphWorksetDescriptor.ResultRoles.Count; roleIndex++)
        {
            var role = GraphWorksetDescriptor.ResultRoles[roleIndex];
            var row = Row(model, prefix + ":Result" + role);
            Operational(row, "OperationId", typeof(Guid));

            foreach (var original in query.GetProperties())
            {
                if (original.FindAnnotation(GraphWorksetDescriptor.OperationalAnnotationName)
                    ?.Value is true)
                {
                    ResultOperational(row, original.Name, original.ClrType);
                }
                else
                {
                    Copy(row, original.Name, original);
                    var copied = row.FindProperty(original.Name)!;
                    copied.SetIsNullable(!original.Name.StartsWith('G'));

                    if (original.FindTypeMapping() is { } mapping)
                    {
                        ((IMutableProperty)copied).SetTypeMapping(mapping);
                    }
                }
            }

            row.SetIsKeyless(false);
            row.SetTableName(installed.TablePrefix + "Result" + role);
            row.SetSchema(installed.Schema);
            var owned = scope
                .Select(property => row.FindProperty(property.Name)!)
                .ToArray();

            var identity = owned
                .Append(row.FindProperty("Sequence")!)
                .ToArray();

            _ = row.FindPrimaryKey()
                ?? row.SetPrimaryKey(identity)
                ?? throw Conflict("Another convention rejected installed operation-result identity.");

            var principal = owner.FindPrimaryKey()!;
            var foreign = row.FindForeignKey(owned, principal, owner)
                ?? row.AddForeignKey(owned, principal, owner, setComponentConfigurationSource: true)
                ?? throw Conflict("Another convention rejected installed operation-result ownership.");

            foreign.SetIsRequired(true);
            foreign.SetDeleteBehavior(DeleteBehavior.Cascade);
        }
    }

    /// <summary>Checks final copied domains without resizing indexed storage after native budgeting.</summary>
    internal static void SealInstalledObserved(
        IConventionModel model,
        GraphBoundDefinition definition,
        ITypeMappingSource mappings
    )
    {
        if (definition.Declaration.Workset is null)
        {
            return;
        }

        var prefix = GraphWorksetDescriptor.Name(definition.Identity);

        var sources = GraphInstalledObservedLayout.Sources(definition);

        // WHY: Seal the captured indexed source inventory after native budgeting has finished.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < sources.Count; sourceIndex++)
        {
            var source = sources[sourceIndex];
            var row = model.FindEntityType(GraphWorksetDescriptor.ObservedRowName(prefix, source.Path))
                ?? throw Conflict("An indexed installed observed source row disappeared after native budgeting.");

            var addressName = prefix + ":Address:" + GraphWorksetDescriptor.Name(source.EntityType.Name);
            var address = model.FindEntityType(addressName)
                ?? throw Conflict("An installed observed source lost its qualified query carrier.");

            var fields = GraphWorksetDescriptor.AddressLayout(definition, source);

            // WHY: Check each indexed address field against its matching stored and query aliases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var fieldIndex = 0; fieldIndex < fields.Count; fieldIndex++)
            {
                var field = fields[fieldIndex];
                var expected = (IProperty)(address.FindProperty(field.Alias)
                    ?? throw Conflict("An installed observed source lost its exact Address alias."));

                var actual = (IProperty)(row.FindProperty(field.Alias)
                    ?? throw Conflict("An installed observed source lost its exact stored alias."));

                try
                {
                    GraphWorksetDescriptor.ValidateCopiedField(expected, actual, mappings);
                }
                catch (GraphMappingException)
                {
                    throw new GraphMappingException(
                        GraphMappingFailureReason.NativeFacetUnsupported,
                        "Installed observed source '"
                        + source.Path
                        + "', field '"
                        + field.Origin.Name
                        + "' changed its copied domain during native index budgeting; a complete lossless lookup "
                        + "layout or an explicitly qualified alternative access algorithm is required.");
                }
            }
        }
    }
}
