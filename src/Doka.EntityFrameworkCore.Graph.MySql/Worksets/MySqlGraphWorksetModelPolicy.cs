namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Preserves native workspace facets before provider budgeting and checks their actual runtime use.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed partial class MySqlGraphWorksetModelPolicy
    : IConventionSetPlugin
{
    private readonly IRelationalTypeMappingSource _mappings;
    private readonly MySqlGraphModelPolicy _native;

    /// <summary>Creates the narrow native schema convention.</summary>
    public MySqlGraphWorksetModelPolicy(
        IRelationalTypeMappingSource mappings,
        IEnumerable<IGraphProviderModelPolicy> policies
    )
    {
        _mappings = mappings;
        _native = policies
            .OfType<MySqlGraphModelPolicy>()
            .Single();
    }

    /// <inheritdoc />
    public ConventionSet ModifyConventions(
        ConventionSet conventionSet
    )
    {
        ArgumentNullException.ThrowIfNull(conventionSet);

        var hasNative = conventionSet
            .ModelFinalizingConventions
            .OfType<NativeConvention>()
            .Any();

        var hasFinalAddresses = conventionSet
            .ModelFinalizingConventions
            .OfType<FinalAddressConvention>()
            .Any();

        if (hasNative && hasFinalAddresses)
        {
            return conventionSet;
        }

        var index = MySqlGraphConventionOrder.IndexBudgetBoundary(conventionSet);

        if (index < 0)
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.NativeFacetUnsupported,
                "The native workset schema requires the provider's index-budget convention.");
        }

        if (!hasNative)
        {
            conventionSet.ModelFinalizingConventions.Insert(index, new NativeConvention(_mappings, _native));
            index++;
        }

        if (!hasFinalAddresses)
        {
            // WHY: Native budgeting can materialize an FK length after the keyless Address
            // fields were declared. Copy final source facets before immutable Graph capture.
            conventionSet.ModelFinalizingConventions.Insert(index + 1, new FinalAddressConvention(_mappings));
        }

        return conventionSet;
    }

    internal static GraphKeyDescriptor NodeKey(
        GraphModelDescriptor descriptor
    ) => descriptor.Sources
        .First(source => source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
        .Key!;

    internal static GraphKeyDescriptor? GraphKey(
        GraphModelDescriptor descriptor
    ) => descriptor.Sources
        .FirstOrDefault(source => source.GraphKey is not null)
        ?.GraphKey;

    /// <summary>Checks immutable component mappings before creating operation rows or temporary tables.</summary>
    internal static void Validate(
        MySqlGraphSession session
    )
    {
        var descriptor = session.Descriptor;
        var query = descriptor.Workset.Model.FindEntityType(descriptor.Workset.NodeEntityName)
            ?? throw Unsupported("The actual model does not contain its predeclared workset root.");

        ValidateComponents(query, "G", GraphKey(descriptor));
        ValidateComponents(query, "K", NodeKey(descriptor));
    }

    /// <summary>Qualifies physical operation keys against the actual page, charset and component limits.</summary>
    internal static async ValueTask<GraphWorksetIdentityLayout> QualifyIdentityLayoutAsync(
        MySqlGraphSession session,
        CancellationToken cancellationToken
    )
    {
        Validate(session);
        session.Validate(cancellationToken);

        var row = session.Descriptor.Workset.Model.FindEntityType(session.Descriptor.Workset.NodeEntityName)!;
        List<IReadOnlyProperty> scope = [row.FindProperty("OperationId")!];
        var originals = new Dictionary<IReadOnlyProperty, GraphNativePropertyFacts>();
        var graph = GraphKey(session.Descriptor);

        if (graph is not null)
        {
            for (var index = 0; index < graph.Components.Count; index++)
            {
                var property = row.FindProperty("G" + index.ToString(CultureInfo.InvariantCulture))!;
                scope.Add(property);
                originals[property] = Native(graph.Components[index]);
            }
        }

        var identity = new List<IReadOnlyProperty>(scope);
        var node = NodeKey(session.Descriptor);

        for (var index = 0; index < node.Components.Count; index++)
        {
            var property = row.FindProperty("K" + index.ToString(CultureInfo.InvariantCulture))!;
            identity.Add(property);
            originals[property] = Native(node.Components[index]);
        }

        var continuation = scope
            .Append(row.FindProperty("Sequence")!)
            .ToArray();

        var maximumComponents = session.RuntimeFacts.IsMariaDb
            ? 32
            : 16;

        var maximum = MaximumKeyBytes(session.RuntimeFacts.PageSize)
            ?? throw Unsupported("The native page size has no qualified DYNAMIC index-key budget.");

        var mappings = session.Context.GetService<IRelationalTypeMappingSource>();
        var characterWidths = new Dictionary<IReadOnlyProperty, int>();

        foreach (var property in identity.Distinct())
        {
            var mapping = ((IProperty)property).GetRelationalTypeMapping();

            if (mapping.StoreTypeNameBase.ToLowerInvariant() is not ("char" or "varchar"))
            {
                continue;
            }

            characterWidths[property] = await CharacterWidthAsync(
                    session,
                    originals.GetValueOrDefault(property),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        // WHY: The source key may fit while the additional operation UUID and graph scope do not.
        var primaryBytes = MySqlGraphIdentityFacts.FullWidth(identity, mappings, characterWidths);
        var continuationBytes = MySqlGraphIdentityFacts.FullWidth(continuation, mappings, characterWidths);

        var operationBytes = MySqlGraphIdentityFacts.FullWidth(
            new[] { row.FindProperty("OperationId")!, row.FindProperty("Sequence")! },
            mappings);

        if (operationBytes is null
            || operationBytes > maximum)
        {
            throw Unsupported("The native operation and sequence identity has no qualified exact physical key.");
        }

        var scopeKeyed = continuation.Length <= maximumComponents
            && continuationBytes is { } scopeBytes
            && scopeBytes <= maximum;

        var identityKeyed = scopeKeyed
            && identity.Count <= maximumComponents
            && primaryBytes is { } identityBytes
            && identityBytes <= maximum;

        session.Validate(cancellationToken);

        return new GraphWorksetIdentityLayout(scopeKeyed, identityKeyed);
    }

    /// <summary>Qualifies an optional full-value lookup without reducing the stored native coordinate domain.</summary>
    internal static async ValueTask<bool> QualifyResultLookupAsync(
        MySqlGraphSession session,
        IEntityType row,
        IReadOnlyList<string> tuple,
        CancellationToken cancellationToken
    )
    {
        session.Validate(cancellationToken);
        var maximum = MaximumKeyBytes(session.RuntimeFacts.PageSize);

        if (tuple.Count
            > (session.RuntimeFacts.IsMariaDb
                ? 32
                : 16)
            || maximum is null)
        {
            return false;
        }

        var properties = tuple
            .Select(name => (IReadOnlyProperty)row.FindProperty(name)!)
            .ToArray();

        var mappings = session.Context.GetService<IRelationalTypeMappingSource>();
        var characterWidths = new Dictionary<IReadOnlyProperty, int>();

        foreach (var property in properties)
        {
            var mapping = ((IProperty)property).GetRelationalTypeMapping();

            if (mapping.StoreTypeNameBase.ToLowerInvariant() is not ("char" or "varchar"))
            {
                continue;
            }

            GraphNativePropertyFacts? native = null;

            if (property.Name.Length > 1
                && int.TryParse(property.Name.AsSpan(1), out var index))
            {
                var key = true switch
                {
                    _ when property.Name[0] == 'G' => GraphKey(session.Descriptor),
                    _ when property.Name[0] == 'E' => session.Descriptor.Sources
                        .FirstOrDefault(source => source.Kind is GraphSourceKind.Edge)
                        ?.Key,
                    _ => NodeKey(session.Descriptor),
                };

                native = key is not null && index < key.Components.Count
                    ? Native(key.Components[index])
                    : null;
            }

            var width = await CharacterWidthAsync(session, native, cancellationToken, true)
                .ConfigureAwait(false);

            if (width == 0)
            {
                return false;
            }

            characterWidths[property] = width;
        }

        var bytes = MySqlGraphIdentityFacts.FullWidth(properties, mappings, characterWidths);
        session.Validate(cancellationToken);

        return bytes is not null && bytes <= maximum;
    }

    internal static async ValueTask<GraphWorksetIdentityLayout> ValidateInstalledSchemaAsync(
        MySqlGraphSession session,
        CancellationToken cancellationToken
    )
    {
        Validate(session);
        var actual = await QualifyIdentityLayoutAsync(session, cancellationToken)
            .ConfigureAwait(false);

        var layout = RequireInstalledIdentityLayout(session);

        if ((layout.ScopeKeyed && !actual.ScopeKeyed)
            || (layout.IdentityKeyed && !actual.IdentityKeyed))
        {
            throw Unsupported("The actual native capacity cannot preserve the declared installed workset identity.");
        }

        var descriptor = session.Descriptor.Workset;
        var owner = descriptor.Model.FindEntityType(descriptor.OwnerEntityName)
            ?? throw Unsupported("The explicit installed operation owner is not mapped.");

        List<IEntityType> entities = [owner];

        // WHY: ValidateInstalledSchemaAsync checks this declared source sequence in stored order and stops at the
        // first invalid coordinate.
        // ReSharper disable once LoopCanBeConvertedToQuery
        foreach (var name in new[]
            {
                descriptor.VisitedEntityName, descriptor.CurrentEntityName, descriptor.NextEntityName,
            })
        {
            entities.Add(
                descriptor.Model.FindEntityType(name)
                ?? throw Unsupported("An explicitly installed workset role is not mapped."));
        }

        await RequireColumnsAsync(session, entities, cancellationToken)
            .ConfigureAwait(false);

        await RequireIndexesAsync(session, owner, false, cancellationToken)
            .ConfigureAwait(false);

        for (var index = 1; index < entities.Count; index++)
        {
            var entity = entities[index];
            await RequireIndexesAsync(session, entity, true, cancellationToken, !layout.IdentityKeyed)
                .ConfigureAwait(false);

            await RequireOwnerAsync(session, entity, owner, cancellationToken)
                .ConfigureAwait(false);
        }

        session.Validate(cancellationToken);

        return layout;
    }

    /// <summary>
    /// Qualifies the actual installed result roles, source domains, owner key and cascading ownership.
    /// </summary>
    internal static async ValueTask ValidateInstalledResultSchemaAsync(
        MySqlGraphSession session,
        CancellationToken cancellationToken
    )
    {
        var layout = session.Descriptor.Workset;
        _ = RequireInstalledIdentityLayout(session);
        var owner = layout.Model.FindEntityType(layout.OwnerEntityName)
            ?? throw Unsupported("An installed result relation requires its explicit operation owner.");

        var roles = layout.InstalledResultEntities.ToArray();
        await RequireColumnsAsync(
                session,
                roles
                    .Prepend(owner)
                    .ToArray(),
                cancellationToken)
            .ConfigureAwait(false);

        await RequireIndexesAsync(session, owner, false, cancellationToken)
            .ConfigureAwait(false);

        for (var index = 0; index < roles.Length; index++)
        {
            var role = roles[index];
            MySqlGraphResultLookupLayout.Require(
                role,
                session.Descriptor,
                index,
                session.Context.GetService<IRelationalTypeMappingSource>());

            await RequireIndexesAsync(session, role, false, cancellationToken, true)
                .ConfigureAwait(false);

            await RequireOwnerAsync(session, role, owner, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private static async ValueTask RequireColumnsAsync(
        MySqlGraphSession session,
        IReadOnlyList<IEntityType> entities,
        CancellationToken cancellationToken
    )
    {
        var sources = new Dictionary<string, GraphPropertyDescriptor>(StringComparer.Ordinal);
        AddKey("G", GraphKey(session.Descriptor));
        AddKey("K", NodeKey(session.Descriptor));
        AddKey("O", NodeKey(session.Descriptor));
        AddKey("S", NodeKey(session.Descriptor));
        AddKey("T", NodeKey(session.Descriptor));
        AddKey(
            "E",
            session.Descriptor.Sources.FirstOrDefault(source => source.Kind is GraphSourceKind.Edge)
                ?.Key);

        List<MySqlGraphNativeColumnFacts.Address> addresses = [];
        var positions = new Dictionary<MySqlGraphNativeColumnFacts.Address, int>();
        List<InstalledColumn> installed = [];
        List<(int Position, IProperty Property, bool Nullable)> mappings = [];

        // WHY: RequireColumnsAsync checks entities in stored order and stops at the first invalid coordinate.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var entityIndex = 0; entityIndex < entities.Count; entityIndex++)
        {
            var entity = entities[entityIndex];
            var table = StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema());

            foreach (var property in entity.GetProperties())
            {
                var position = Address(
                    new MySqlGraphNativeColumnFacts.Address(
                        table.Schema,
                        table.Name,
                        property.GetColumnName(table)!));

                mappings.Add((position, property, property.IsColumnNullable(table)));
                List<int> sourcePositions = [];

                if (sources.TryGetValue(property.Name, out var source))
                {
                    // WHY: RequireColumnsAsync checks source.NativeFacts in stored order and stops at the first
                    // invalid coordinate.
                    // ReSharper disable once ForCanBeConvertedToForeach
                    for (var sourceIndex = 0; sourceIndex < source.NativeFacts.Count; sourceIndex++)
                    {
                        var facts = source.NativeFacts[sourceIndex];
                        var sourcePosition = Address(
                            new MySqlGraphNativeColumnFacts.Address(
                                facts.Schema,
                                facts.TableName ?? throw Unsupported("An installed identity has no source table."),
                                facts.ColumnName ?? throw Unsupported("An installed identity has no source column.")));

                        mappings.Add((sourcePosition, source.Metadata, facts.IsNullable));
                        sourcePositions.Add(sourcePosition);
                    }
                }

                installed.Add(new InstalledColumn(property.Name, position, sourcePositions.ToArray()));
            }
        }

        var columns = await MySqlGraphNativeColumnFacts
            .ReadAsync(session, addresses, cancellationToken)
            .ConfigureAwait(false);

        // WHY: RequireColumnsAsync checks mappings in stored order and stops at the first invalid coordinate.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < mappings.Count; index++)
        {
            var (position, property, nullable) = mappings[index];

            if (!MySqlGraphNativeColumnFacts.MatchesMappedColumn(columns[position], property, nullable))
            {
                throw Unsupported("An installed identity column differs from its mapped native representation.");
            }
        }

        var operational = new Dictionary<string, MySqlGraphNativeColumnFacts.Column>(StringComparer.Ordinal);

        // WHY: RequireColumnsAsync checks installed in stored order and stops at the first invalid coordinate.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < installed.Count; index++)
        {
            var expected = installed[index];
            var column = columns[expected.Position];

            if (expected.SourcePositions.Count == 0)
            {
                if (operational.TryGetValue(expected.Name, out var previous)
                    && !MySqlGraphNativeColumnFacts.SameRepresentation(previous, column))
                {
                    throw Unsupported("Installed operational columns have incompatible native representations.");
                }

                operational[expected.Name] = column;
            }

            // WHY: RequireColumnsAsync checks expected.SourcePositions in stored order and stops at the first invalid
            // coordinate.
            // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
            for (var sourceIndex = 0; sourceIndex < expected.SourcePositions.Count; sourceIndex++)
            {
                // WHY: PK/FK shape alone does not preserve equality when only a node column's collation drifts.
                if (!MySqlGraphNativeColumnFacts.SameRepresentation(
                    column,
                    columns[expected.SourcePositions[sourceIndex]]))
                {
                    throw Unsupported("An installed identity column differs from its physical native source.");
                }
            }
        }

        return;

        void AddKey(
            string prefix,
            GraphKeyDescriptor? key
        )
        {
            if (key is null)
            {
                return;
            }

            for (var index = 0; index < key.Components.Count; index++)
            {
                if (key.Components[index].Property is { } property)
                {
                    sources.Add(prefix + index.ToString(CultureInfo.InvariantCulture), property);
                }
            }
        }

        int Address(
            MySqlGraphNativeColumnFacts.Address address
        )
        {
            if (positions.TryGetValue(address, out var position))
            {
                return position;
            }

            position = addresses.Count;
            positions.Add(address, position);
            addresses.Add(address);

            return position;
        }
    }

    private static async ValueTask RequireIndexesAsync(
        MySqlGraphSession session,
        IEntityType entity,
        bool continuation,
        CancellationToken cancellationToken,
        bool exactInventory = false
    )
    {
        var table = StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema());
        var primary = entity.FindPrimaryKey()!.Properties;
        var identity = primary
            .Select(property => property.GetColumnName(table)!)
            .ToArray();

        var continuationKey = continuation
            ? entity
                .GetIndexes()
                .SingleOrDefault(index => index.IsUnique)
                ?.Properties
            ?? (primary[^1].Name == "Sequence"
                ? primary
                : throw Unsupported("An installed workset lost its declared unique continuation."))
            : [];

        var order = continuationKey
            .Select(property => property.GetColumnName(table)!)
            .ToArray();

        var parameters = TableParameters(session, entity);
        var expected = new Dictionary<string, (string[] Columns, bool Unique)>(StringComparer.Ordinal);
        var observed = new Dictionary<string, int>(StringComparer.Ordinal);

        if (exactInventory)
        {
            expected.Add("PRIMARY", (identity, true));

            foreach (var index in entity.GetIndexes())
            {
                expected.Add(
                    index.GetDatabaseName()!,
                    (index
                        .Properties
                        .Select(property =>
                            property.GetColumnName(table)!)

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray(), index.IsUnique));
            }
        }

        var primaryFound = false;
        var orderFound = !continuation;
        string? indexName = null;
        var count = 0;
        var primaryMatches = true;
        var orderMatches = true;
        var fullUniqueBtree = true;
        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            reader = await MySqlGraphCommand
                .ReadAsync(
                    session,
                    $$"""
                    SELECT INDEX_NAME, SEQ_IN_INDEX, COLUMN_NAME, SUB_PART, NON_UNIQUE, INDEX_TYPE,
                     COLLATION{{
                         (exactInventory
                             ? $$"""
                             , {{
                                 (session.RuntimeFacts.IsMariaDb
                                     ? "IGNORED"
                                     : "IS_VISIBLE")
                             }}
                             """
                             : "")
                     }} FROM information_schema.STATISTICS WHERE TABLE_SCHEMA =
                     COALESCE(@schema, DATABASE()) AND TABLE_NAME = @table ORDER BY INDEX_NAME,
                     SEQ_IN_INDEX
                    """,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            while (await reader
                .DbDataReader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                var name = reader.DbDataReader.GetString(0);

                if (indexName is not null
                    && !StringComparer.Ordinal.Equals(name, indexName))
                {
                    Observe();
                    count = 0;
                    primaryMatches = true;
                    orderMatches = true;
                    fullUniqueBtree = true;
                }

                indexName = name;

                // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter does
                // not block; the async overload would only add a state machine per cell.
                // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
                var column = reader.DbDataReader.IsDBNull(2)
                    ? null
                    : reader.DbDataReader.GetString(2);

                if (exactInventory)
                {
                    var position = observed.GetValueOrDefault(name);

                    if (!expected.TryGetValue(name, out var declaration)
                        || position >= declaration.Columns.Length
                        || column != declaration.Columns[position]
                        || reader.DbDataReader.GetInt32(1) != position + 1
                        || !reader.DbDataReader.IsDBNull(3)
                        || reader.DbDataReader.GetInt32(4) == 0 != declaration.Unique
                        || reader.DbDataReader.GetString(5) != "BTREE"
                        || reader.DbDataReader.IsDBNull(6)
                        || reader.DbDataReader.GetString(6) != "A"
                        || reader.DbDataReader.IsDBNull(7)
                        || reader.DbDataReader.GetString(7)
                        != (session.RuntimeFacts.IsMariaDb
                            ? "NO"
                            : "YES"))
                    {
                        throw Unsupported("An installed result index differs from its exact full-value inventory.");
                    }

                    observed[name] = position + 1;
                }

                primaryMatches &= count < identity.Length && StringComparer.Ordinal.Equals(column, identity[count]);
                orderMatches &= count < order.Length && StringComparer.Ordinal.Equals(column, order[count]);
                fullUniqueBtree &= reader.DbDataReader.GetInt32(1) == count + 1
                    && reader.DbDataReader.IsDBNull(3)
                    && reader.DbDataReader.GetInt32(4) == 0
                    && StringComparer.OrdinalIgnoreCase.Equals(reader.DbDataReader.GetString(5), "BTREE")
                    && !reader.DbDataReader.IsDBNull(6)
                    && reader.DbDataReader.GetString(6) == "A";

                count++;
            }

            Observe();
        }
        catch (Exception original)
        {
            failure = original;
        }

        // WHY: Native reader disposal must retain an earlier observation or cancellation failure.
        failure = await GraphReadCleanup
            .CaptureAsync(reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        session.Validate(cancellationToken);

        if (!primaryFound
            || !orderFound)
        {
            throw Unsupported("The installed schema does not prove its complete full-value identity and continuation.");
        }

        if (exactInventory
            && expected.Any(index =>
                observed.GetValueOrDefault(index.Key) != index.Value.Columns.Length))
        {
            throw Unsupported("An installed result index is missing from its actual native inventory.");
        }

        return;

        void Observe()
        {
            primaryFound |= indexName == "PRIMARY" && fullUniqueBtree && primaryMatches && count == identity.Length;
            orderFound |= continuation && fullUniqueBtree && orderMatches && count == order.Length;
        }
    }

    private static async ValueTask RequireOwnerAsync(
        MySqlGraphSession session,
        IEntityType entity,
        IEntityType owner,
        CancellationToken cancellationToken
    )
    {
        var table = StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema());
        var ownerTable = StoreObjectIdentifier.Table(owner.GetTableName()!, owner.GetSchema());
        var relationship = entity
            .GetForeignKeys()
            .Single(key => key.PrincipalEntityType == owner);

        var dependent = relationship
            .Properties
            .Select(property => property.GetColumnName(table)!)
            .ToArray();

        var principal = relationship
            .PrincipalKey
            .Properties
            .Select(property => property.GetColumnName(ownerTable)!)
            .ToArray();

        var parameters = new List<MySqlGraphParameter>(TableParameters(session, entity));
        var text = parameters[0].Mapping;
        parameters.Add(new MySqlGraphParameter("ownerSchema", text, owner.GetSchema(), true));
        parameters.Add(new MySqlGraphParameter("ownerTable", text, owner.GetTableName(), false));
        string? name = null;
        var count = 0;
        var matches = true;
        var found = false;
        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            reader = await MySqlGraphCommand
                .ReadAsync(
                    session,
                    """
                    SELECT CONSTRAINT_NAME, ORDINAL_POSITION, COLUMN_NAME, REFERENCED_COLUMN_NAME
                     FROM information_schema.KEY_COLUMN_USAGE WHERE TABLE_SCHEMA = COALESCE(@schema,
                     DATABASE()) AND TABLE_NAME = @table AND REFERENCED_TABLE_SCHEMA =
                     COALESCE(@ownerSchema, DATABASE()) AND REFERENCED_TABLE_NAME = @ownerTable ORDER BY
                     CONSTRAINT_NAME, ORDINAL_POSITION
                    """,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            while (await reader
                .DbDataReader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                var constraint = reader.DbDataReader.GetString(0);

                if (name is not null
                    && !StringComparer.Ordinal.Equals(name, constraint))
                {
                    found |= matches && count == dependent.Length;
                    count = 0;
                    matches = true;
                }

                name = constraint;
                matches &= count < dependent.Length
                    && reader.DbDataReader.GetInt32(1) == count + 1
                    && StringComparer.Ordinal.Equals(reader.DbDataReader.GetString(2), dependent[count])
                    && StringComparer.Ordinal.Equals(reader.DbDataReader.GetString(3), principal[count]);

                count++;
            }

            found |= matches && count == dependent.Length;
        }
        catch (Exception original)
        {
            failure = original;
        }

        // WHY: Native reader disposal must retain an earlier observation or cancellation failure.
        failure = await GraphReadCleanup
            .CaptureAsync(reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        session.Validate(cancellationToken);

        if (!found)
        {
            throw Unsupported("The installed schema does not prove its complete operation-owner foreign key.");
        }
    }

    private static IReadOnlyList<MySqlGraphParameter> TableParameters(
        MySqlGraphSession session,
        IEntityType entity
    )
    {
        var text = session
                .Context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(string))
            ?? throw Unsupported("Installed schema qualification requires a mapped text parameter.");

        return
        [
            new MySqlGraphParameter("schema", text, entity.GetSchema(), true),
            new MySqlGraphParameter("table", text, entity.GetTableName(), false),
        ];
    }

    private static async ValueTask<int> CharacterWidthAsync(
        MySqlGraphSession session,
        GraphNativePropertyFacts? facts,
        CancellationToken cancellationToken,
        bool referenceFallback = false
    )
    {
        var mapping = session
                .Context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(string))
            ?? throw Unsupported("Native character-set qualification requires a mapped text parameter.");

        string sql;
        IReadOnlyList<MySqlGraphParameter>? parameters;

        if (facts is { TableName: not null, ColumnName: not null }
            && (facts.Collation is not null || facts.CharacterSet is null))
        {
            // WHY: Explicit collations override defaults, including UCA names that do not identify a charset.
            sql = """
            SELECT cs.MAXLEN FROM information_schema.COLUMNS AS c INNER JOIN
             information_schema.CHARACTER_SETS AS cs ON cs.CHARACTER_SET_NAME = c.CHARACTER_SET_NAME WHERE
             c.TABLE_SCHEMA = COALESCE(@schema, DATABASE()) AND c.TABLE_NAME = @table AND c.COLUMN_NAME =
             @column
            """;

            parameters =
            [
                new MySqlGraphParameter("schema", mapping, facts.Schema, true),
                new MySqlGraphParameter("table", mapping, facts.TableName, false),
                new MySqlGraphParameter("column", mapping, facts.ColumnName, false),
            ];
        }
        else if (facts?.Collation is not null)
        {
            if (referenceFallback)
            {
                return 0;
            }

            throw Unsupported("A collated native component has no physical column for charset qualification.");
        }
        else if (facts?.CharacterSet is { } charset)
        {
            sql = "SELECT MAXLEN FROM information_schema.CHARACTER_SETS WHERE CHARACTER_SET_NAME = @charset";
            parameters = [new MySqlGraphParameter("charset", mapping, charset.Value, false)];
        }
        else
        {
            // WHY: The private UUID uses this CREATE's database default rather than a host entity's defaults.
            sql = """
            SELECT MAXLEN FROM information_schema.CHARACTER_SETS WHERE CHARACTER_SET_NAME =
             @@character_set_database
            """;

            parameters = null;
        }

        var width = 0;
        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            reader = await MySqlGraphCommand
                .ReadAsync(session, sql, parameters, cancellationToken)
                .ConfigureAwait(false);

            if (!await reader
                .DbDataReader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                if (!referenceFallback)
                {
                    throw Unsupported("The native character set did not provide a finite indexed character width.");
                }
            }
            else
            {
                // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter does
                // not block; the async overload would only add a state machine per cell.
                // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
                width = referenceFallback && reader.DbDataReader.IsDBNull(0)
                    ? 0
                    : reader.DbDataReader.GetInt32(0);
            }
        }
        catch (Exception original)
        {
            failure = original;
        }

        // WHY: Preserve failed native qualification together with any independent reader cleanup failure.
        failure = await GraphReadCleanup
            .CaptureAsync(reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        session.Validate(cancellationToken);

        return true switch
        {
            _ when width > 0 => width,
            _ when referenceFallback => 0,
            _ => throw Unsupported("The native character set returned an invalid indexed character width."),
        };
    }

    internal static GraphNativePropertyFacts Native(
        GraphPropertyDescriptor property
    )
    {
        var facts = property.NativeFacts;

        if (facts.Count == 0
            || facts.Any(fact => fact.ColumnType is null)
            || facts
                .Select(fact => (fact.ColumnType, fact.Collation, fact.ProviderClrType,
                    fact.MaxLength, fact.Precision, fact.Scale, fact.Unicode, fact.CharacterSet))
                .Distinct()
                .Count()
            != 1)
        {
            throw Unsupported("A workset component has no single qualified native scalar mapping.");
        }

        return facts[0];
    }

    /// <summary>Returns the qualified DYNAMIC full-key budget for the selected native page size.</summary>
    internal static long? MaximumKeyBytes(
        long pageSize
    ) => pageSize switch
    {
        4096 => 768,
        8192 => 1536,
        16384 or 32768 or 65536 => 3072,
        _ => null,
    };

    internal static GraphNativePropertyFacts Native(
        GraphKeyComponentDescriptor component
    )
    {
        if (component.Property is { } property)
        {
            return Native(property);
        }

        var facts = component.NativeValue
            ?? throw Unsupported("A virtual workset coordinate has no qualified native scalar facts.");

        return new GraphNativePropertyFacts(
            string.Empty,
            string.Empty,
            null,
            null,
            null,
            facts.ColumnType,
            facts.Collation,
            facts.ProviderClrType,
            false,
            facts.MaxLength,
            facts.Precision,
            facts.Scale,
            facts.Unicode) { CharacterSet = facts.CharacterSet };
    }

    private static void ValidateComponents(
        IEntityType query,
        string prefix,
        GraphKeyDescriptor? key
    )
    {
        if (key is null)
        {
            return;
        }

        for (var index = 0; index < key.Components.Count; index++)
        {
            var source = key.Components[index];
            var facts = Native(source);
            var target = query.FindProperty(prefix + index.ToString(CultureInfo.InvariantCulture));

            if (target is null
                || target.ClrType != source.ClrType
                || target.IsNullable
                || target.GetTypeMapping()
                    .Converter?.ProviderClrType
                != source.Converter?.ProviderClrType
                || target.GetMaxLength() != facts.MaxLength
                || target.GetPrecision() != facts.Precision
                || target.GetScale() != facts.Scale)
            {
                throw Unsupported("A workset component differs from its mapped native source.");
            }
        }
    }

    private static GraphQueryException Unsupported(
        string message
    ) => new(GraphQueryFailureReason.UnsupportedCombination, message);

    private sealed record InstalledColumn(
        string Name,
        int Position,
        IReadOnlyList<int> SourcePositions
    );

    /// <summary>Refreshes only query Address fields from the actual post-budget source mapping.</summary>
    private sealed class FinalAddressConvention : IModelFinalizingConvention
    {
        private readonly IRelationalTypeMappingSource _mappings;

        public FinalAddressConvention(
            IRelationalTypeMappingSource mappings
        )
        {
            _mappings = mappings;
        }

        /// <inheritdoc />
        public void ProcessModelFinalizing(
            IConventionModelBuilder modelBuilder,
            IConventionContext<
                IConventionModelBuilder> context
        )
        {
            var model = modelBuilder.Metadata;
            var definitions = GraphModelCompiler.Bind(model, GraphDeclarationStore.Get((IMutableModel)model));

            // WHY: Apply and seal each definition's copied address and observed-result metadata in definition order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < definitions.Count; index++)
            {
                GraphWorksetModelConvention.ApplyAddresses(model, definitions[index], _mappings);
                GraphWorksetModelConvention.SealInstalledObserved(model, definitions[index], _mappings);
                MySqlGraphResultLookupLayout.Seal(model, definitions[index], _mappings);
            }
        }
    }

    /// <summary>Copies configured native facets without forcing type mapping on a mutable EF model.</summary>
    private sealed class NativeConvention : IModelFinalizingConvention
    {
        private readonly IRelationalTypeMappingSource _mappings;
        private readonly MySqlGraphModelPolicy _native;

        internal NativeConvention(
            IRelationalTypeMappingSource mappings,
            MySqlGraphModelPolicy native
        )
        {
            _mappings = mappings;
            _native = native;
        }

        public void ProcessModelFinalizing(
            IConventionModelBuilder modelBuilder,
            IConventionContext<
                IConventionModelBuilder> context
        )
        {
            var model = modelBuilder.Metadata;
            var definitions = GraphModelCompiler.Bind(model, GraphDeclarationStore.Get((IMutableModel)model));

            // WHY: Plugin enumeration order must not place native facet capture before the helper rows exist.
            GraphWorksetModelConvention.Apply(model, definitions, _mappings);

            // WHY: The list is indexable; the index loop follows the loop rule for indexable collections that
            // are not arrays.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var definitionIndex = 0; definitionIndex < definitions.Count; definitionIndex++)
            {
                var definition = definitions[definitionIndex];
                var prefix = GraphWorksetDescriptor.Name(definition.Identity);
                var node = definition.Sources.FirstOrDefault(source =>
                    source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode);

                var graph = definition.Sources.FirstOrDefault(source => source.GraphKey is not null);
                var observedEntities = GraphWorksetDescriptor
                    .InstalledObservedEntitiesFor(definition)
                    .Concat(GraphWorksetDescriptor.InstalledResultEntitiesFor(definition))
                    .ToHashSet(ReferenceEqualityComparer.Instance);

                foreach (var entity in model
                    .GetEntityTypes()
                    .Where(entity =>
                        entity.Name.StartsWith(prefix + ":", StringComparison.Ordinal)))
                {
                    var resultRole = entity.Name == prefix + ":Result"
                        || GraphWorksetDescriptor.ResultRoles.Any(role =>
                            entity.Name == prefix + ":Result" + role);

                    foreach (var property in entity
                        .GetProperties()
                        .Where(property => property
                            .FindAnnotation(GraphWorksetDescriptor.OperationalAnnotationName)
                            ?.Value is true))
                    {
                        var mapping = _mappings.FindMapping(property.ClrType)
                            ?? throw Unsupported("A private operational field has no standalone native mapping.");

                        var mutable = (IMutableProperty)property;

                        // WHY: Operational properties keep the private logical primitive contract.
                        // Native transport conversion belongs to the trusted standalone TypeMapping;
                        // copying it onto the property makes it indistinguishable from a Host codec.
                        mutable.SetValueConverter((ValueConverter?)null);
                        mutable.SetProviderClrType(
                            resultRole && property.ClrType.IsEnum
                                ? Enum.GetUnderlyingType(property.ClrType)
                                : property.ClrType);

                        mutable.SetColumnType(mapping.StoreType);
                        mutable.SetMaxLength(mapping.Size);
                        mutable.SetPrecision(mapping.Precision);
                        mutable.SetScale(mapping.Scale);
                        mutable.SetIsUnicode(mapping.IsUnicode);
                        mutable.SetIsFixedLength(mapping.IsFixedLength);

                        // WHY: A model-level DefaultTypeMapping must not remap this private primitive on demand.
                        mutable.SetTypeMapping(mapping);

                        if (observedEntities.Contains(entity))
                        {
                            ApplyInstalledStagingPolicy(property);
                        }
                    }

                    if (entity.GetTableName() is { } tableName)
                    {
                        if (tableName.Length > 64)
                        {
                            throw Unsupported("A physical workset table name exceeds the native identifier limit.");
                        }

                        entity.SetAnnotation("Doka:MySql:StorageEngine", "InnoDB");
                    }

                    Copy(entity, "G", graph, graph?.GraphKey);
                    Copy(entity, "K", node, node?.Key);

                    if (resultRole)
                    {
                        foreach (var keyPrefix in new[] { "O", "S", "T" })
                        {
                            Copy(entity, keyPrefix, node, node?.Key);
                        }

                        var edge = definition.Sources.FirstOrDefault(source => source.Kind is GraphSourceKind.Edge);
                        Copy(entity, "E", edge, edge?.Key);

                        if (entity.GetTableName() is not null)
                        {
                            foreach (var property in entity.GetProperties())
                            {
                                ApplyInstalledStagingPolicy(property);
                            }
                        }
                    }
                }

                GraphWorksetModelLayout.Apply(
                    model,
                    definition,
                    properties => _native.CanCreateOptionalIndex(
                        properties
                            .Cast<IConventionProperty>()
                            .ToArray()),
                    Unsupported);

                MySqlGraphResultLookupLayout.Apply(model, definition, _mappings);

                // WHY: ProcessModelFinalizing checks definition.Sources in stored order and stops at the first
                // invalid coordinate.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var sourceIndex = 0; sourceIndex < definition.Sources.Count; sourceIndex++)
                {
                    var source = definition.Sources[sourceIndex];

                    if (source.EntityType.FindPrimaryKey() is null
                        || StoreObjectIdentifier.Create(source.EntityType, StoreObjectType.Table) is not { } table)
                    {
                        continue;
                    }

                    var names = new[]
                    {
                        prefix + ":Address:" + GraphWorksetDescriptor.Name(source.EntityType.Name),
                        GraphWorksetDescriptor.ObservedRowName(prefix, source.Path),
                    };

                    foreach (var name in names)
                    {
                        if (model.FindEntityType(name) is not { } address)
                        {
                            continue;
                        }

                        if (address.GetTableName() is { Length: > 64 })
                        {
                            throw Unsupported("An installed observed physical table name exceeds the native limit.");
                        }

                        var layout = name == names[0]
                            ? GraphWorksetDescriptor.NativeReadLayout(definition, source)
                            : GraphWorksetDescriptor.AddressLayout(definition, source);

                        // WHY: Copy each source field's facets into its matching address or observed carrier before
                        // applying staging policy.
                        // ReSharper disable once ForCanBeConvertedToForeach
                        for (var fieldIndex = 0; fieldIndex < layout.Count; fieldIndex++)
                        {
                            var field = layout[fieldIndex];

                            var facts = _native
                                .CaptureProperty(source.EntityType, field.Origin)
                                .Single(fact =>
                                    fact.TableName == table.Name && fact.Schema == table.Schema);

                            var target = address.FindProperty(field.Alias)!;
                            MySqlGraphCopiedColumnFacets.Apply(target, facts);

                            if (address.GetTableName() is not null)
                            {
                                ApplyInstalledStagingPolicy(target);
                            }
                        }
                    }
                }
            }
        }

        private void ApplyInstalledStagingPolicy(
            IConventionProperty property
        )
        {
            var mapping = _mappings.FindMapping((IProperty)property)
                ?? throw Unsupported(
                    "An installed staging field lost its native mapping: "
                    + property.DeclaringType.Name
                    + "."
                    + property.Name
                    + ".");

            var mutable = (IMutableProperty)property;
            mutable.RemoveAnnotation(RelationalAnnotationNames.DefaultValue);
            mutable.SetComputedColumnSql(null);
            mutable.SetDefaultValueSql(MySqlGraphStageColumnPolicy.RequiredDefaultSql(mapping, property.IsNullable));
            mutable.ValueGenerated = ValueGenerated.Never;
        }

        private void Copy(
            IConventionEntityType destination,
            string prefix,
            GraphBoundSource? source,
            GraphBoundKey? key
        )
        {
            if (source is null
                || key is null)
            {
                return;
            }

            for (var index = 0; index < key.Components.Count; index++)
            {
                if (key.Components[index].Property is { } property)
                {
                    Copy(
                        destination,
                        prefix + index.ToString(CultureInfo.InvariantCulture),
                        source,
                        Array.AsReadOnly<IConventionProperty>([property]),
                        false);
                }
            }
        }

        private void Copy(
            IConventionEntityType destination,
            string prefix,
            GraphBoundSource? source,
            ReadOnlyCollection<IConventionProperty>? properties,
            bool indexed = true
        )
        {
            if (source is null
                || properties is null)
            {
                return;
            }

            var table = StoreObjectIdentifier.Create(source.EntityType, StoreObjectType.Table);

            if (table is null)
            {
                return;
            }

            for (var index = 0; index < properties.Count; index++)
            {
                var property = properties[index];
                var target = destination.FindProperty(
                    indexed
                        ? prefix + index.ToString(CultureInfo.InvariantCulture)
                        : prefix);

                if (target is null)
                {
                    continue;
                }

                var facts = _native
                    .CaptureProperty(source.EntityType, property)
                    .Single(fact =>
                        fact.TableName == table.Value.Name && fact.Schema == table.Value.Schema);

                MySqlGraphCopiedColumnFacets.Apply(target, facts);
            }
        }
    }
}
