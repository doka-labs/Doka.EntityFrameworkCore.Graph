namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Declares only full result tuples consumed by the existing finite role inventory.</summary>
internal static class MySqlGraphResultLookupLayout
{
    /// <summary>Adds optional full-value lookup keys before the provider budgets installed indexes.</summary>
    internal static void Apply(
        IConventionModel model,
        GraphBoundDefinition definition,
        IRelationalTypeMappingSource mappings
    )
    {
        if (definition.Declaration.Workset is null)
        {
            return;
        }

        var prefix = GraphWorksetDescriptor.Name(definition.Identity);

        for (var role = 0; role < GraphWorksetDescriptor.ResultRoles.Count; role++)
        {
            var row = model.FindEntityType(prefix + ":Result" + GraphWorksetDescriptor.ResultRoles[role])!;
            var tuples = GraphResultLookupLayout.Tuples(row, role, definition);
            var properties = tuples
                .Select(tuple => tuple
                    .Select(column => row.FindProperty(column)!)
                    .ToArray())
                .ToArray();

            var eligible = properties
                .Select(tuple => ModelEligible(tuple, mappings))
                .ToArray();

            var covers = GraphResultLookupLayout.Covers(tuples, eligible);

            // WHY: Apply covering result indexes by original tuple purpose position to keep generated names tied to the
            // layout.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var coverIndex = 0; coverIndex < covers.Count; coverIndex++)
            {
                var index = covers[coverIndex];

                var lookup = row.FindIndex(properties[index])
                    ?? row.AddIndex(properties[index])
                    ?? throw Invalid("Another convention rejected a complete result lookup tuple.");

                lookup.SetIsUnique(false);
                lookup.SetDatabaseName(GraphResultLookupLayout.Name(index));
            }
        }
    }

    /// <summary>Rejects copied coordinate domain resizing after native index budgeting.</summary>
    internal static void Seal(
        IConventionModel model,
        GraphBoundDefinition definition,
        IRelationalTypeMappingSource mappings
    )
    {
        if (definition.Declaration.Workset is null)
        {
            return;
        }

        var prefix = GraphWorksetDescriptor.Name(definition.Identity);
        var query = model.FindEntityType(prefix + ":Result")!;

        foreach (var row in GraphWorksetDescriptor.InstalledResultEntitiesFor(definition))
        {
            foreach (var property in row
                .GetIndexes()
                .SelectMany(index => index.Properties)
                .Distinct())
            {
                GraphWorksetDescriptor.ValidateCopiedField(
                    (IProperty)query.FindProperty(property.Name)!,
                    (IProperty)property,
                    mappings);
            }
        }
    }

    /// <summary>Requires the generated model to retain every model-qualified lookup and no invented tuple.</summary>
    internal static void Require(
        IEntityType row,
        GraphModelDescriptor definition,
        int role,
        IRelationalTypeMappingSource mappings
    )
    {
        var tuples = GraphResultLookupLayout.Tuples(row, role, definition);
        var properties = tuples
            .Select(tuple => tuple
                .Select(column => row.FindProperty(column)!)
                .ToArray())
            .ToArray();

        var eligible = properties
            .Select(tuple => ModelEligible(tuple, mappings))
            .ToArray();

        var covers = GraphResultLookupLayout.Covers(tuples, eligible);

        // WHY: Check every qualified covering tuple against its expected result index name and uniqueness.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var coverIndex = 0; coverIndex < covers.Count; coverIndex++)
        {
            var index = covers[coverIndex];

            var lookup = row.FindIndex(properties[index]);

            if (lookup is not { IsUnique: false }
                || lookup.GetDatabaseName() != GraphResultLookupLayout.Name(index))
            {
                var actual = string.Join(
                    "; ",
                    row
                        .GetIndexes()
                        .Select(candidate =>
                            candidate.GetDatabaseName()
                            + "("
                            + string.Join(
                                ",",
                                candidate.Properties.Select(property =>
                                    property.Name))
                            + ") unique="
                            + candidate.IsUnique));

                throw Invalid(
                    "Installed result metadata lost a complete qualified native lookup tuple: "
                    + row.Name
                    + ", expected="
                    + GraphResultLookupLayout.Name(index)
                    + "("
                    + string.Join(",", tuples[index])
                    + "), actual="
                    + actual
                    + ".");
            }
        }

        if (row
                .GetIndexes()
                .Count()
            != covers.Count)
        {
            throw Invalid("Installed result metadata has an undeclared lookup tuple.");
        }
    }

    // WHY: Offline declarations use the explicit standard 16 KiB profile; native sessions
    // independently qualify their actual page size before accepting or creating a lookup.
    /// <summary>Qualifies a complete optional tuple under the explicit standard offline model profile.</summary>
    internal static bool ModelEligible(
        IReadOnlyList<IReadOnlyProperty> properties,
        IRelationalTypeMappingSource mappings
    ) => properties.Count <= 16
        && MySqlGraphIdentityFacts.FullWidth(properties, mappings) is { } width
        && MySqlGraphWorksetModelPolicy.MaximumKeyBytes(16384) is { } maximum
        && width <= maximum;

    private static GraphMappingException Invalid(
        string message
    ) => new(GraphMappingFailureReason.InvalidManifest, message);
}
