namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Binds one actual native table and its scalar SQL without owning a transaction or identity policy.</summary>
internal sealed partial class MySqlGraphMutationTable
{
    private readonly ISqlGenerationHelper _sql;

    internal MySqlGraphMutationTable(
        IEntityType metadata,
        ISqlGenerationHelper sql
    )
    {
        _sql = sql;
        Metadata = metadata;
        Store = StoreObjectIdentifier.Table(
            metadata.GetTableName()
            ?? throw Invariant("A protected source requires an actual table."),
            metadata.GetSchema());

        Properties = metadata
            .GetProperties()
            .Where(property => property.GetColumnName(Store) is not null)

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        Address = sql.DelimitIdentifier(Store.Name, Store.Schema);
    }

    /// <summary>Gets the actual immutable model entity represented by this native table.</summary>
    internal IEntityType Metadata { get; }

    /// <summary>Gets the complete physical store address, independently of canonical component order.</summary>
    internal StoreObjectIdentifier Store { get; }

    /// <summary>Gets the ordered actual scalar columns used by bounded native readers.</summary>
    internal IProperty[] Properties { get; }

    /// <summary>Gets the native provider-delimited physical address.</summary>
    internal string Address { get; }

    /// <summary>Gets the immutable metadata presence plan, independently of native fact authority.</summary>
    internal GraphModelFactSelection.PresenceCondition Presence => field ??= GraphModelFactSelection
        .ImplicitPresence(Metadata);

    /// <summary>Gets an actual required model component without reconstructing a column mapping.</summary>
    internal IProperty Property(
        string name
    ) => Metadata.FindProperty(name)
        ?? throw Invariant("An installed adjacency role lost a required actual mapped component.");

    /// <summary>
    /// Delimits an actual physical column and optional qualified alias through the existing provider.
    /// </summary>
    internal string Column(
        IProperty property,
        string? alias = null
    ) => $$"""
        {{
            (alias is null
                ? string.Empty
                : $$"""{{_sql.DelimitIdentifier(alias)}}.""")
        }}{{
            _sql.DelimitIdentifier(
                property.GetColumnName(Store)
                ?? throw Invariant("A protected physical component has no actual column."))
        }}
        """;

    /// <summary>Renders native equality/NULL predicates with each actual mapped parameter exactly once.</summary>
    internal string Match(
        IReadOnlyDictionary<IProperty, object?> values,
        List<MySqlGraphParameter> parameters,
        string? alias = null
    ) => MatchCore(values, parameters, alias, indexed: false);

    /// <summary>Uses indexed FromSql slots while preserving the same native mapped equality predicates.</summary>
    internal string MatchSqlRoot(
        IReadOnlyDictionary<IProperty, object?> values,
        List<MySqlGraphParameter> parameters,
        string? alias = null
    ) => MatchCore(values, parameters, alias, indexed: true);

    private string MatchCore(
        IReadOnlyDictionary<IProperty, object?> values,
        List<MySqlGraphParameter> parameters,
        string? alias,
        bool indexed
    )
    {
        if (values.Count == 0)
        {
            return "1 = 1";
        }

        var parts = new List<string>(values.Count);

        foreach (var (property, value) in values)
        {
            var column = Column(property, alias);

            if (indexed)
            {
                column = MySqlGraphSourceQuery.SqlRootLiteral(column);
            }

            if (value is null)
            {
                parts.Add($$"""{{column}} IS NULL""");
            }
            else
            {
                var ordinal = parameters.Count.ToString(CultureInfo.InvariantCulture);
                var name = "guard" + ordinal;
                parameters.Add(new MySqlGraphParameter(name, property.GetRelationalTypeMapping(), value, false));

                // WHY: EF can rename a DbParameter when the same root is nested. Indexed
                // slots let EF render that actual name instead of leaving stale SQL tokens.
                parts.Add(
                    $$"""
                    {{column}} = {{
                        (indexed
                            ? $$"""{{{ordinal}}}"""
                            : $$"""@{{name}}""")
                    }}
                    """);
            }
        }

        return string.Join(" AND ", parts);
    }

    /// <summary>Renders the existing mutation assignments through the same native parameter authority.</summary>
    internal string Assign(
        IReadOnlyDictionary<IProperty, object?> values,
        List<MySqlGraphParameter> parameters
    )
    {
        var assignments = new List<string>(values.Count);

        foreach (var (property, value) in values)
        {
            var name = "set" + parameters.Count.ToString(CultureInfo.InvariantCulture);
            parameters.Add(
                new MySqlGraphParameter(
                    name,
                    property.GetRelationalTypeMapping(),
                    value,
                    property.IsNullable));

            assignments.Add($$"""{{Column(property)}} = @{{name}}""");
        }

        return string.Join(", ", assignments);
    }

    /// <summary>
    /// Inserts explicitly supplied scalar columns on the same protected frame, recording possible dispatch.
    /// </summary>
    internal ValueTask<int> InsertAsync(
        MySqlGraphWriteProtection protection,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken
    )
    {
        // WHY: A qualified shared-row read does not establish the physical effect of an original insertion.
        MySqlGraphWriterSourceQuery.ValidatePhysicalShape(Metadata);
        var parameters = new List<MySqlGraphParameter>(values.Count);
        var columns = new List<string>(values.Count);
        var slots = new List<string>(values.Count);

        foreach (var (property, value) in values)
        {
            var name = "insert" + parameters.Count.ToString(CultureInfo.InvariantCulture);
            columns.Add(Column(property));
            slots.Add($$"""@{{name}}""");
            parameters.Add(
                new MySqlGraphParameter(
                    name,
                    property.GetRelationalTypeMapping(),
                    value,
                    property.IsNullable));
        }

        // WHY: A command can throw before its producer returns any handle. Keep dispatch history
        // on the existing boundary rather than relying on successful allocation or affected counts.
        protection.BeforeEffect();

        return MySqlGraphCommand.ExecuteAsync(
            protection.Frame.Lease,
            protection.Frame.Execution,
            $$"""
            INSERT INTO {{Address}} ({{string.Join(", ", columns)}}) VALUES ({{string.Join(", ", slots)}})
            """,
            parameters,
            cancellationToken);
    }

    /// <summary>Captures the exact native output locator of a single independent generated insertion.</summary>
    internal async ValueTask<IReadOnlyDictionary<IProperty, object?>> InsertReturningAsync(
        MySqlGraphWriteProtection protection,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken
    )
    {
        var runtime = await protection
            .Frame
            .GetRuntimeFactsAsync(cancellationToken)
            .ConfigureAwait(false);

        MySqlGraphWriterSourceQuery.ValidatePhysicalShape(Metadata);
        var locator = Metadata.FindPrimaryKey()
                ?.Properties
            ?? throw Invariant("Generated insertion requires an exact physical output locator.");

        var parameters = new List<MySqlGraphParameter>(values.Count);
        var columns = new List<string>(values.Count);
        var slots = new List<string>(values.Count);

        foreach (var (property, value) in values)
        {
            var name = "insert" + parameters.Count.ToString(CultureInfo.InvariantCulture);
            columns.Add(Column(property));
            slots.Add($$"""@{{name}}""");
            parameters.Add(
                new MySqlGraphParameter(
                    name,
                    property.GetRelationalTypeMapping(),
                    value,
                    property.IsNullable));
        }

        var insert = $$"""
            INSERT INTO {{Address}} ({{string.Join(", ", columns)}}) VALUES ({{string.Join(", ", slots)}})
            """;

        var selection = string.Join(", ", locator.Select(property => Column(property)));
        var sql = runtime.IsMariaDb
            ? $$"""{{insert}} RETURNING {{selection}}"""
            : MySqlGeneratedLocatorSql(insert, selection, locator, values, parameters);

        RelationalDataReader? reader = null;
        Exception? failure = null;
        var output = new Dictionary<IProperty, object?>(locator.Count);

        try
        {
            protection.BeforeEffect();
            var returned = await MySqlGraphCommand
                .ReadMappedNativeAsync(
                    protection.Frame,
                    sql,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            reader = returned.Reader;
            var native = returned.NativeReader
                ?? throw Invariant(
                    "Generated insertion has no genuine nonsuppressed native returning reader.");

            if (native.FieldCount != locator.Count)
            {
                throw Invariant("Generated insertion returned a different physical locator layout.");
            }

            if (!await native
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invariant("Native generated insertion returned no physical output.");
            }

            protection.Frame.Execution.AcquireTransition();

            for (var index = 0; index < locator.Count; index++)
            {
                var property = locator[index];
                output.Add(
                    property,
                    MySqlGraphProjection.Snapshot(
                        property,
                        MySqlGraphValueReader.ReadValue(native, index, property.GetRelationalTypeMapping())));
            }

            if (await native
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invariant("A single generated insertion returned multiple originals.");
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(protection.Frame.Boundary, reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        protection.Validate();

        return output;
    }

    /// <summary>Updates only explicitly selected values at a protected complete physical locator.</summary>
    internal ValueTask<int> UpdateAsync(
        MySqlGraphWriteProtection protection,
        IReadOnlyDictionary<IProperty, object?> address,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken
    )
    {
        MySqlGraphWriterSourceQuery.ValidatePhysicalShape(Metadata);

        if (address.Count == 0
            || values.Count == 0)
        {
            throw Invariant("An update requires a complete protected locator and explicit values.");
        }

        var parameters = new List<MySqlGraphParameter>(address.Count + values.Count);
        var assignments = Assign(values, parameters);
        var predicate = Match(address, parameters);
        protection.BeforeEffect();

        return MySqlGraphCommand.ExecuteAsync(
            protection.Frame.Lease,
            protection.Frame.Execution,
            $$"""UPDATE {{Address}} SET {{assignments}} WHERE {{predicate}}""",
            parameters,
            cancellationToken);
    }

    /// <summary>Requires the actual declared original FK of this exclusively owned derived table.</summary>
    internal GraphAdjacencyOriginalDescriptor RequireOriginalWitness(
        MySqlGraphWriteProtection.CurrentPage page,
        object?[] row
    )
    {
        page.RequireRow(page.Owner, row);
        var protection = page.Owner.Protection;
        var adjacency = protection.Descriptor.Adjacency
            ?? throw Invariant("An original copy requires its actual adjacency definition.");

        if (page.Source.Kind is not GraphSourceKind.Edge)
        {
            throw Invariant("A derived original requires its actual admitted edge source page.");
        }

        var role = adjacency.Tables.SingleOrDefault(table => table.EntityName == Metadata.Name);

        if (role?.Role is not (GraphAdjacencyTableRole.MultiOwner
            or GraphAdjacencyTableRole.SimpleArc
            or GraphAdjacencyTableRole.CompactOriginal))
        {
            throw Invariant("Only the actual derived original owner can copy its original witness.");
        }

        var decoder = adjacency.Originals.Single(original => original.SourcePaths.Contains(page.Source.Path));
        var sourceTable = StoreObjectIdentifier.Create(page.Source.Metadata, StoreObjectType.Table)
            ?? throw Invariant("The current original has no actual physical table.");

        var witness = decoder
            .WitnessTuple
            .Select(property => property.Metadata)
            .ToArray();

        var principal = decoder
            .ScopedPrincipalTuple
            .Select(property => property.Metadata)
            .ToArray();

        if (!decoder.PrincipalTable.Equals(sourceTable)
            || witness.Length == 0
            || witness.Length != principal.Length
            || witness.Any(property => !Properties.Contains(property))
            || principal.Any(property => property.GetColumnName(sourceTable) is null)
            || Metadata
                .GetForeignKeys()
                .All(key => !(key.Properties.SequenceEqual(witness)
                    && key.PrincipalKey.Properties.SequenceEqual(principal))))
        {
            throw Invariant("The derived witness lost its exact declared physical original FK.");
        }

        return decoder;
    }

    /// <summary>
    /// Copies one rebuild original without roundtripping its physical witness through model values.
    /// </summary>
    internal async ValueTask<int> InsertRebuildOriginalAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        ulong generation,
        MySqlGraphWriteProtection.CurrentPage page,
        object?[] row,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken
    )
    {
        scope.RequireRebuildGeneration(generation);
        page.RequireRow(scope, row);
        MySqlGraphWriterSourceQuery.ValidatePhysicalShape(Metadata);
        var protection = scope.Protection;
        var frame = protection.Frame;
        MySqlGraphMutationScope.NativeObservation? processing = null;
        MySqlGraphNativeReadDependency.RowInputs? inputs = null;
        List<MySqlGraphParameter> parameters = [];
        string? sql = null;
        Exception? failure = null;

        try
        {
            processing = frame.BeginNativeScalarObservation(cancellationToken);
            inputs = page.NativeInputs(row);
            var decoder = RequireOriginalWitness(page, row);
            var source = new MySqlGraphMutationTable(page.Source.Metadata, _sql);
            var primary = page.Source.Metadata.FindPrimaryKey()
                    ?.Properties
                ?? throw Invariant("A rebuild copy requires its actual complete source primary key.");

            var copied = new Dictionary<IProperty, IProperty>(ReferenceEqualityComparer.Instance);

            for (var index = 0; index < decoder.WitnessTuple.Count; index++)
            {
                copied.Add(decoder.WitnessTuple[index].Metadata, decoder.ScopedPrincipalTuple[index].Metadata);
            }

            var selected = values
                .Keys
                .Concat(copied.Keys)
                .Distinct()
                .ToArray();

            var columns = new string[selected.Length];
            var payload = new string[selected.Length];

            for (var index = 0; index < selected.Length; index++)
            {
                var property = selected[index];

                if (!Properties.Contains(property))
                {
                    throw Invariant("A rebuild copy requires actual columns of its selected derived owner.");
                }

                columns[index] = Column(property);

                if (copied.TryGetValue(property, out var origin))
                {
                    payload[index] = source.Column(origin, "original");
                }
                else
                {
                    var name = "copy" + parameters.Count.ToString(CultureInfo.InvariantCulture);
                    parameters.Add(
                        new MySqlGraphParameter(
                            name,
                            property.GetRelationalTypeMapping(),
                            values[property],
                            property.IsNullable));

                    payload[index] = $$"""@{{name}}""";
                }
            }

            var uses = primary
                .Select((property, index) => (index, property))
                .ToArray();

            var predicate = MySqlGraphSourceQuery.NativeInputPredicate(source, "original", inputs, uses, parameters);
            sql = $$"""
                INSERT INTO {{Address}} ({{string.Join(", ", columns)}}) SELECT {{string.Join(", ", payload)}}
                 FROM {{source.Address}} AS `original` WHERE {{predicate}}
                """;

            processing.Value.RequireScalarCurrent(frame, cancellationToken);
            inputs.RequireCurrent(frame, protection.Descriptor);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        if (processing is { } observation)
        {
            try
            {
                observation.Dispose();
            }
            catch (Exception cleanup)
            {
                failure = MySqlGraphMutationCleanup.Append(frame.Boundary, failure, cleanup);
            }
        }

        GraphReadCleanup.Throw(failure);
        var actualInputs = inputs ?? throw Invariant("The rebuild copy lost its actual native source inputs.");
        var statement = sql ?? throw Invariant("The rebuild copy lost its generated native statement.");
        actualInputs.RequireCurrent(frame, protection.Descriptor);
        scope.RequireRebuildGeneration(generation);
        protection.BeforeEffect();
        var affected = await MySqlGraphCommand
            .ExecuteWorkspaceAsync(
                frame,
                statement,
                parameters,
                actualInputs.Dependency,
                Completed,
                cancellationToken)
            .ConfigureAwait(false);

        actualInputs.RequireCurrent(frame, protection.Descriptor);
        scope.RequireRebuildGeneration(generation);

        return affected;

        void Completed(
            int count
        )
        {
            actualInputs.RequireCurrent(frame, protection.Descriptor);

            if (count != 1)
            {
                throw Invariant("The native rebuild copy did not insert exactly one protected original witness.");
            }
        }
    }

    /// <summary>Deletes an exact native tuple on the existing frame without acquiring transaction ownership.</summary>
    internal ValueTask<int> DeleteAsync(
        MySqlGraphWriteProtection protection,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken
    )
    {
        // WHY: Deleting a logical optional dependent need not delete its physical principal row.
        MySqlGraphWriterSourceQuery.ValidatePhysicalShape(Metadata);

        if (values.Count == 0)
        {
            throw Invariant("A derived mutation requires its complete protected native address.");
        }

        var parameters = new List<MySqlGraphParameter>(values.Count);
        var predicate = Match(values, parameters);
        protection.BeforeEffect();

        return MySqlGraphCommand.ExecuteAsync(
            protection.Frame.Lease,
            protection.Frame.Execution,
            $$"""DELETE FROM {{Address}} WHERE {{predicate}}""",
            parameters,
            cancellationToken);
    }

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
