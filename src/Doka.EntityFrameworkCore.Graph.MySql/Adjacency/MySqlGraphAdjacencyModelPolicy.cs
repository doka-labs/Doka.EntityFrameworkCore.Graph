namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Seals private native primitives and renders total predicates from the common bound layout.</summary>
internal static class MySqlGraphAdjacencyModelPolicy
{
    internal static void Qualify(
        GraphBoundAdjacency adjacency,
        IRelationalTypeMappingSource mappings,
        MySqlGraphModelPolicy policy
    )
    {
        foreach (var original in adjacency.Originals)
        {
            if (!MySqlGraphIdentityFacts.IsInnoDb(original.PrincipalEntity.Model, original.PrincipalTable))
            {
                throw Unsupported("A native original witness requires a qualified InnoDB principal table.");
            }
        }

        foreach (var endpoint in adjacency.Endpoints)
        {
            if (StoreObjectIdentifier.Create(endpoint.PrincipalEntity, StoreObjectType.Table) is not { } table
                || !MySqlGraphIdentityFacts.IsInnoDb(endpoint.PrincipalEntity.Model, table))
            {
                throw Unsupported("A native endpoint witness requires a qualified InnoDB principal table.");
            }
        }

        foreach (var entity in adjacency.Tables.Values)
        {
            if (entity.GetTableName() is not { Length: > 0 and <= 64 })
            {
                throw Unsupported("An adjacency table requires a native identifier of at most 64 characters.");
            }

            if (entity
                    .GetProperties()
                    .Count()
                > 1017)
            {
                throw Unsupported("The selected native adjacency layout exceeds the InnoDB column limit.");
            }

            entity.SetAnnotation("Doka:MySql:StorageEngine", "InnoDB");

            foreach (var property in entity
                .GetProperties()
                .Where(property =>
                    property.FindAnnotation(GraphAdjacencyDescriptor.OperationalAnnotationName)
                        ?.Value is true))
            {
                var type = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
                var storeType = property.Name switch
                {
                    "ActiveShape" or "TargetShape" or "ShapeDigest" => "binary(32)",
                    "OnlineToken" => "binary(32)",
                    "ShapeDocument" => "longblob",
                    _ => null,
                };

                // WHY: Private primitives must not inherit a Host domain DefaultTypeMapping or codec.
                var mapping = mappings.FindMapping(type, storeType)
                    ?? throw Unsupported("A private adjacency primitive has no qualified native mapping.");

                GraphModelValidator.ValidateSelectedMapping(property, mapping);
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

                if (property.ValueGenerated is ValueGenerated.OnAdd)
                {
                    // WHY: The native convention consumes this enum annotation on the existing OnAdd property.
                    mutable.SetAnnotation(
                        "Doka:MySql:ValueGenerationStrategy",
                        MySqlValueGenerationStrategy.AutoIncrement);
                }
            }
        }

        foreach (var binding in adjacency.Columns)
        {
            var source = binding.Source;
            var entity = (IConventionEntityType)source.DeclaringType;
            var tables = MySqlGraphIdentityFacts
                .PhysicalTables(entity)
                .Where(table => source.GetColumnName(table) is not null)
                .ToArray();

            if (tables.Length != 1)
            {
                throw Unsupported("An adjacency component requires one actual physical source column.");
            }

            var mapping = mappings.FindMapping((IProperty)source)
                ?? throw Unsupported("An adjacency source component has no native mapping.");

            GraphModelValidator.ValidateSelectedMapping(source, mapping);
            var target = binding.Destination;

            // WHY: Native character affinity and inline finite facets belong to the existing column authority.
            // Inheriting a model collation onto BINARY or numeric witnesses can change native FK compatibility.
            var column = policy
                .CaptureProperty(entity, source)
                .Single(fact => fact.TableName == tables[0].Name
                    && fact.Schema == tables[0].Schema);

            MySqlGraphCopiedColumnFacets.Apply(target, column);
        }
    }

    internal static IReadOnlyList<GraphAdjacencyCheckRequirement> Checks(
        GraphBoundAdjacency adjacency,
        IRelationalTypeMappingSource mappings,
        ISqlGenerationHelper sql
    ) => GraphRelationalAdjacencyChecks.Checks(adjacency, mappings, sql);

    private static GraphMappingException Unsupported(
        string message
    ) => new(GraphMappingFailureReason.NativeFacetUnsupported, message);
}
