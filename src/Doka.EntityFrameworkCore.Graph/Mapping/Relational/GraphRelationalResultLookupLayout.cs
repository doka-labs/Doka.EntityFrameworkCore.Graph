namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Installs the consumed role tuple union using each provider's complete native index qualification.</summary>
internal static class GraphRelationalResultLookupLayout
{
    /// <summary>Adds only qualified full-value nonunique indexes to explicitly installed private result rows.</summary>
    internal static void Apply(
        IConventionModel model,
        GraphBoundDefinition definition,
        IRelationalTypeMappingSource mappings,
        GraphRelationalWorkspaceDialect dialect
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
                .Select(tuple => dialect.CanIndexLookup(
                    tuple
                        .Select(property => Value(
                            (RelationalTypeMapping)(property.FindTypeMapping()
                                ?? mappings.FindMapping((IProperty)property)
                                ?? throw Invalid("A result lookup lost its copied native mapping.")),
                            property.GetCollation(),
                            property.GetMaxLength()))
                        .ToArray()))
                .ToArray();

            var covers = GraphResultLookupLayout.Covers(tuples, eligible);

            // WHY: Use indexed traversal of the index list to apply model conventions in their stored order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var coverIndex = 0; coverIndex < covers.Count; coverIndex++)
            {
                var index = covers[coverIndex];

                var lookup = row.FindIndex(properties[index])
                    ?? row.AddIndex(properties[index])
                    ?? throw Invalid("Another convention rejected a complete native result lookup.");

                lookup.SetIsUnique(false);
                lookup.SetDatabaseName(IndexName(row, index));
            }
        }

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

    /// <summary>Rejects generated model drift from the same provider-qualified role purpose union.</summary>
    internal static void Require(
        IEntityType row,
        GraphModelDescriptor definition,
        int role,
        GraphRelationalWorkspaceDialect dialect
    )
    {
        var tuples = GraphResultLookupLayout.Tuples(row, role, definition);
        var properties = tuples
            .Select(tuple => tuple
                .Select(column => row.FindProperty(column)!)
                .ToArray())
            .ToArray();

        var eligible = properties
            .Select(tuple => dialect.CanIndexLookup(
                tuple
                    .Select(property =>
                        Value(property.GetRelationalTypeMapping(), null, property.GetMaxLength()))
                    .ToArray()))
            .ToArray();

        var covers = GraphResultLookupLayout.Covers(tuples, eligible);

        // WHY: Use indexed traversal of the index list to validate installed lookup coverage in its selected tuple
        // order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var coverIndex = 0; coverIndex < covers.Count; coverIndex++)
        {
            var index = covers[coverIndex];

            var lookup = row.FindIndex(properties[index]);
            var name = IndexName(row, index);

            if (lookup is not { IsUnique: false }
                || lookup.GetDatabaseName() != name)
            {
                throw Invalid(
                    "Installed result metadata lost a complete qualified native lookup tuple: row '"
                    + row.Name
                    + "', expected ("
                    + string.Join(",", tuples[index])
                    + ") named '"
                    + name
                    + "', actual ["
                    + string.Join(
                        "; ",
                        row
                            .GetIndexes()
                            .Select(actual =>
                                actual.GetDatabaseName()
                                + "("
                                + string.Join(
                                    ",",
                                    actual.Properties.Select(property =>
                                        property.Name))
                                + "), unique="
                                + actual.IsUnique))
                    + "].");
            }
        }

        if (row
                .GetIndexes()
                .Count()
            != covers.Count)
        {
            throw Invalid("Installed result metadata contains an undeclared native lookup tuple.");
        }
    }

    /// <summary>Reuses actual mapping facets for model and runtime qualification without domain inference.</summary>
    internal static GraphNativeValueFacts Value(
        RelationalTypeMapping mapping,
        string? collation,
        int? declaredMaximumLength = null
    ) => new(
        mapping.StoreType,
        mapping.Converter?.ProviderClrType ?? mapping.ClrType,
        mapping.Size ?? declaredMaximumLength,
        mapping.Precision,
        mapping.Scale,
        mapping.IsUnicode,
        collation,
        mapping.Converter)
    {
        Mapping = mapping,
        IsColumnTypeConfigured = true,
    };

    private static string IndexName(
        IReadOnlyEntityType row,
        int index
    )
    {
        var digest = Convert.ToHexString(
            SHA256.HashData(
                Encoding.UTF8.GetBytes(
                    row.GetSchema() + ":" + row.GetTableName() + ":" + row.Name)));

        return string.Concat(
            "DokaLookup_".AsSpan(),
            digest.AsSpan(0, 24),
            "_".AsSpan(),
            index
                .ToString(CultureInfo.InvariantCulture)
                .AsSpan());
    }

    private static GraphMappingException Invalid(
        string message
    ) => new(GraphMappingFailureReason.InvalidManifest, message);
}
