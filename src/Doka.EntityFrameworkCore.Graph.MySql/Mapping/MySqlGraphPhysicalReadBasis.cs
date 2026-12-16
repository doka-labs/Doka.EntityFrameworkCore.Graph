namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Qualifies the actual one-table relational read shape without granting native protection or DML.</summary>
internal static class MySqlGraphPhysicalReadBasis
{
    // WHY: Only the finalized EF layout belongs to the entity's lifetime. Never cache database
    // observations, query predicates, ownership or failed checks across operations.
    private static readonly ConditionalWeakTable<IEntityType, object> s_validatedLayouts = new();
    private static readonly object s_valid = new();

    internal static bool HasFixedLayout(
        IEntityType metadata
    ) => metadata.GetType() == typeof(RuntimeEntityType) && metadata.Model.GetType() == typeof(RuntimeModel);

    /// <summary>Selects finite source comparison and presence inputs without native authority.</summary>
    internal static IReadOnlyList<IProperty> RequiredColumns(
        GraphBinding binding,
        GraphSourceDescriptor source
    )
    {
        var presence = GraphModelFactSelection.ImplicitPresenceProperties(source.Metadata);
        var primary = source.Metadata.FindPrimaryKey()
                ?.Properties
            ?? Array.Empty<IProperty>();

        var textLocator = primary.Any(IsTextLocator);
        var binaryOrigin = source
            .Metadata
            .GetProperties()
            .Any(MySqlGraphNativeBinaryCarrier.IsCandidate);

        if (!textLocator
            && !binaryOrigin)
        {
            return presence.Count == 0
                ? Array.Empty<IProperty>()
                : presence
                    .Cast<IProperty>()
                    .ToArray();
        }

        var selected = presence.Cast<IProperty>();

        if (textLocator)
        {
            // WHY: Native index direction does not identify a text column's comparison domain.
            // Its fresh charset/collation facts belong to this same held source witness.
            selected = selected.Concat(primary.Where(IsTextLocator));

            // WHY: A node key that is unique across all instances leaves the graph key outside the
            // primary key. The scoped comparison needs the same native facts for both columns.
            selected = selected.Concat(
                (source.GraphKey?.Properties ?? [])
                .Select(property => property.Metadata)
                .Where(IsTextLocator));
        }

        if (binaryOrigin)
        {
            var binary = GraphWorksetDescriptor
                .AddressFields(binding.Descriptor, source)
                .Select(field => field.Origin)
                .Where(MySqlGraphNativeBinaryCarrier.IsCandidate);

            selected = selected.Concat(binary);
        }

        return selected
            .Distinct()
            .ToArray();
    }

    private static bool IsTextLocator(
        IProperty property
    ) => MySqlGraphIdentityFacts.ScalarTypeNameBase(property.GetRelationalTypeMapping()) is "char"
        or "varchar"
        or "tinytext"
        or "text"
        or "mediumtext"
        or "longtext"
        or "enum"
        or "set";

    /// <summary>
    /// Retains one fresh column witness under the exact source locator and actual native scalar loan.
    /// </summary>
    internal static async ValueTask<MySqlGraphNativeColumnFacts.ProtectedColumns?> ReadSourceColumnsAsync(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphSourceDescriptor source,
        MySqlGraphNativeLocator locator,
        CancellationToken cancellationToken
    )
    {
        var properties = RequiredColumns(binding, source);

        if (properties.Count == 0)
        {
            return null;
        }

        MySqlGraphNativeColumnFacts.ProtectedColumns? columns = null;

        try
        {
            using var observation = frame.BeginNativeScalarObservation(cancellationToken);

            // WHY: Metadata preflight cannot authorize a later read. This existing factory reads
            // fresh native columns after retained MDL and owns the exact source/locator epoch.
            columns = await MySqlGraphNativeColumnFacts
                .ReadProtectedAsync(
                    frame,
                    observation,
                    binding,
                    source,
                    locator,
                    properties,
                    cancellationToken)
                .ConfigureAwait(false);

            return columns;
        }
        catch (Exception primary)
        {
            var cleanup = GraphReadCleanup.Capture(columns, null);
            GraphReadCleanup.Throw(
                cleanup is null
                    ? primary
                    : MySqlGraphMutationCleanup.Append(frame.Boundary, primary, cleanup));

            throw;
        }
    }

    /// <summary>Requires complete mapped PK and column aliases for one actual physical source population.</summary>
    internal static void Validate(
        IEntityType metadata
    )
    {
        if (!HasFixedLayout(metadata))
        {
            ValidateLayout(metadata);

            return;
        }

        s_validatedLayouts.GetValue(
            metadata,
            static entity =>
            {
                ValidateLayout(entity);

                return s_valid;
            });
    }

    private static void ValidateLayout(
        IEntityType metadata
    )
    {
        var store = FlatStore(metadata);
        var mappings = metadata
            .GetTableMappings()
            .Where(mapping => mapping.Table.Name == store.Name && mapping.Table.Schema == store.Schema)
            .ToArray();

        if (mappings.Length != 1)
        {
            throw Unsupported("The source has no single actual relational table mapping.");
        }

        var table = mappings[0].Table;
        var locator = metadata.FindPrimaryKey()
                ?.Properties
            ?? throw Unsupported("The current read has no complete actual mapped primary key.");

        var primary = table.PrimaryKey
            ?? throw Unsupported("The relational table has no complete primary-key column mapping.");

        if (locator.Count != primary.Columns.Count
            || locator
                .Where((property, index) => !ReferenceEquals(table.FindColumn(property), primary.Columns[index]))
                .Any())
        {
            throw Unsupported("The source locator differs from the complete actual relational primary key.");
        }

        foreach (var property in metadata.GetProperties())
        {
            if (property.GetColumnName(store) is not { } columnName)
            {
                continue;
            }

            var column = table.FindColumn(property);

            if (column is null
                || column.Name != columnName
                || column.PropertyMappings.All(alias => !(ReferenceEquals(alias.Property, property)
                    && ReferenceEquals(alias.TableMapping.Table, table))))
            {
                throw Unsupported("A consumed source property lost its actual relational column alias.");
            }
        }

        // WHY: A table name alone cannot establish row sharing. Follow EF's actual
        // relational row-internal relationships while retaining each source's own metadata.
        var roots = new HashSet<IEntityType> { metadata.GetRootType() };
        var links = table
            .EntityTypeMappings
            .SelectMany(mapping => table.GetRowInternalForeignKeys((IEntityType)mapping.TypeBase))
            .Distinct()
            .ToArray();

        CloseSharedRoots(roots, links);

        if (table.EntityTypeMappings.Any(mapping => !roots.Contains(((IEntityType)mapping.TypeBase).GetRootType())))
        {
            throw Unsupported("A table alias has no actual shared-row relationship to this source.");
        }

        RequireImplicitPresence(metadata, table);
    }

    private static StoreObjectIdentifier FlatStore(
        IEntityType metadata
    )
    {
        var stores = MySqlGraphIdentityFacts
            .PhysicalTables(metadata)
            .ToArray();

        if (stores.Length != 1
            || metadata.GetViewName() is not null
            || metadata.IsOwned()
            || metadata
                .GetComplexProperties()
                .Any()
            || metadata
                .GetDerivedTypes()
                .Any()
            || metadata.GetMappingStrategy() is "TPT" or "TPC")
        {
            throw Unsupported("This current read requires one flat or selected leaf TPH physical source.");
        }

        return stores[0];
    }

    /// <summary>Extends the root set until it contains every root sharing a row with one of its members.</summary>
    private static void CloseSharedRoots(
        HashSet<IEntityType> roots,
        IForeignKey[] links
    )
    {
        var changed = true;

        while (changed)
        {
            changed = false;

            foreach (var link in links)
            {
                var principal = link.PrincipalEntityType.GetRootType();
                var dependent = link.DeclaringEntityType.GetRootType();

                if (roots.Contains(principal)
                    || roots.Contains(dependent))
                {
                    changed |= roots.Add(principal);
                    changed |= roots.Add(dependent);
                }
            }
        }
    }

    private static void RequireImplicitPresence(
        IEntityType metadata,
        ITable table
    )
    {
        // WHY: RequireImplicitPresence checks this declared source sequence in stored order and stops at the first
        // invalid
        // coordinate.
        // ReSharper disable once LoopCanBeConvertedToQuery
        foreach (var input in GraphModelFactSelection.ImplicitPresenceProperties(metadata))
        {
            if (table.FindColumn((IProperty)input) is null)
            {
                throw Unsupported("An implicit optional-presence input lost its actual relational column.");
            }
        }
    }

    private static GraphQueryException Unsupported(
        string message
    ) => new(GraphQueryFailureReason.UnsupportedCombination, message);
}
