namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Closes a finite native scalar layout over actual scoped source membership.</summary>
internal sealed class MySqlGraphDirectQuery : IDisposable
{
    private readonly MySqlGraphNativeReadDependency _dependency;
    private IQueryable<object?[]>? _query;

    private MySqlGraphDirectQuery(
        MySqlGraphMutationScope frame,
        GraphModelDescriptor definition,
        GraphSourceDescriptor source,
        IQueryable<object?[]> query,
        Origin[] origins,
        IProperty[] properties,
        int[] useOrdinals,
        int maximum,
        MySqlGraphNativeReadDependency dependency,
        MySqlGraphNativeColumnFacts.ProtectedColumns? sourceColumns,
        MySqlGraphWriterSourceQuery.BoundRoot.CurrentView? currentView,
        MySqlGraphObservedRelation? observedRelation = null,
        IProperty? stageSequence = null
    )
    {
        Frame = frame;
        Source = source;
        Definition = definition;
        _dependency = dependency;
        SourceColumns = sourceColumns;
        CurrentView = currentView;
        ObservedRelation = observedRelation;
        _query = query;
        Origins = origins;
        Properties = properties;
        UseOrdinals = useOrdinals;
        Maximum = maximum;
        StageSequence = stageSequence;
    }

    internal MySqlGraphMutationScope Frame { get; }
    internal GraphModelDescriptor Definition { get; }

    internal GraphSourceDescriptor Source { get; }
    internal MySqlGraphNativeReadDependency Dependency => _dependency;
    internal MySqlGraphNativeColumnFacts.ProtectedColumns? SourceColumns { get; }

    internal MySqlGraphWriterSourceQuery.BoundRoot.CurrentView? CurrentView { get; }

    internal MySqlGraphObservedRelation? ObservedRelation { get; }

    internal IProperty? StageSequence { get; }
    internal IQueryable<object?[]> Query => _query ?? throw new ObjectDisposedException(nameof(MySqlGraphDirectQuery));
    internal IReadOnlyList<Origin> Origins { get; }
    internal IReadOnlyList<IProperty> Properties { get; }
    internal IReadOnlyList<int> UseOrdinals { get; }
    internal int Maximum { get; }
    internal IReadOnlyList<ModelOrigin> Models { get; private set; } = Array.Empty<ModelOrigin>();

    /// <summary>Releases only this closed-query metadata owner; native pages have independent ownership.</summary>
    public void Dispose()
    {
        if (_query is null)
        {
            return;
        }

        _query = null;
        Frame.Execution.Release(1);
    }

    /// <summary>Combines finite raw origins and the requested model payload in one bounded native statement.</summary>
    internal static MySqlGraphDirectQuery CreateJoint(
        MySqlGraphMutationScope frame,
        GraphModelDescriptor definition,
        GraphSourceDescriptor source,
        IQueryable ordinaryRoot,
        IReadOnlyList<IProperty> modelProperties,
        IReadOnlyList<IProperty> rawProperties,
        int maximum,
        MySqlGraphNativeReadDependency dependency = default,
        MySqlGraphNativeColumnFacts.ProtectedColumns? sourceColumns = null
    ) => WithModels(
        Create(
            frame,
            definition,
            source,
            ordinaryRoot,
            rawProperties,
            maximum,
            dependency,
            sourceColumns),
        modelProperties);

    /// <summary>Projects one genuine current cursor or page without introducing an ordinary snapshot read.</summary>
    internal static MySqlGraphDirectQuery CreateCurrent(
        MySqlGraphWriterSourceQuery.BoundRoot.CurrentView view,
        IReadOnlyList<IProperty> selected,
        int maximum
    )
    {
        view.RequireCurrent();

        return CreateCore(
            view.Frame,
            view.Definition,
            view.Source,
            view.Query,
            selected,
            maximum,
            view.Dependency,
            view.SourceColumns,
            view);
    }

    /// <summary>Combines current model and native reads under the same actual captured current-view recipe.</summary>
    internal static MySqlGraphDirectQuery CreateJointCurrent(
        MySqlGraphWriterSourceQuery.BoundRoot.CurrentView view,
        IReadOnlyList<IProperty> modelProperties,
        IReadOnlyList<IProperty> rawProperties,
        int maximum
    ) => WithModels(CreateCurrent(view, rawProperties, maximum), modelProperties);

    /// <summary>Reads only a genuinely published copied population in its actual operation sequence.</summary>
    internal static MySqlGraphDirectQuery CreateObserved(
        MySqlGraphObservedRelation relation,
        MySqlGraphObservedRelation.ObservedQueryInputs inputs,
        IReadOnlyList<IProperty> selectedOrigins,
        LambdaExpression? participation,
        int maximum,
        IReadOnlyList<IQueryable>? externalRoots = null
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maximum);
        var frame = relation.Frame;
        var definition = relation.Binding.Descriptor;
        relation.RequireCurrent(frame, definition);
        inputs.RequireCurrent(frame, definition);
        inputs.RequireRelation(relation);

        if (relation.Count == 0)
        {
            throw Invalid("The actual empty observed population has completed EOF without a physical stage read.");
        }

        frame.Execution.Retain(1);

        try
        {
            var source = relation.Layout.Source;
            var layout = RawLayout.Create(source, relation.Layout.Fields, selectedOrigins);
            var raw = relation.Query;
            var dependency = MySqlGraphNativeReadDependency.FromObservedInputs(inputs);
            dependency.RequireQueryProvider(raw.Provider);
            var metadata = (IEntityType)layout.Carriers[0].DeclaringType;
            var sequence = metadata.FindProperty("Sequence")
                ?? throw Invalid("An observed native projection lost its operational sequence carrier.");

            if (sequence.ClrType != typeof(long)
                || relation.Layout.Sequence.ClrType != typeof(long))
            {
                throw Invalid("An observed native projection requires its exact operational sequence type.");
            }

            if (participation is not null)
            {
                if (participation.Parameters.Count != 1
                    || participation.Parameters[0].Type != raw.ElementType
                    || participation.ReturnType != typeof(bool))
                {
                    throw Invalid("An observed native predicate requires its actual carrier row and Boolean body.");
                }

                raw = MySqlGraphObservedQueryPlan.Filter(raw, participation, inputs, externalRoots);
            }

            raw = MySqlGraphSourceQuery.Ordered(raw, [sequence]);
            var row = Expression.Parameter(raw.ElementType, "observedNativeRow");
            var query = ReadQuery(raw, row, layout.Carriers, maximum, sequence);
            var result = new MySqlGraphDirectQuery(
                frame,
                definition,
                source,
                query,
                layout.Origins,
                layout.Properties,
                layout.UseOrdinals,
                maximum,
                dependency,
                relation.SourceColumns,
                null,
                relation,
                sequence);

            result.RequireDependency();
            result.RequireSourceColumns();

            return result;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(MySqlGraphMutationCleanup.Release(frame.Boundary, frame.Execution, 1, primary));

            throw;
        }
    }

    private static MySqlGraphDirectQuery WithModels(
        MySqlGraphDirectQuery query,
        IReadOnlyList<IProperty> modelProperties
    )
    {
        try
        {
            var table = Table(query.Source);
            var models = new ModelOrigin[modelProperties.Count];

            for (var index = 0; index < models.Length; index++)
            {
                var property = modelProperties[index];

                if (query
                        .Source
                        .Metadata
                        .GetProperties()
                        .All(candidate => !ReferenceEquals(candidate, property))
                    || property.GetColumnName(table) is null)
                {
                    throw Invalid("A model payload slot requires its actual source property and physical column.");
                }

                models[index] = new ModelOrigin(
                    property,
                    "M" + index.ToString(CultureInfo.InvariantCulture),
                    checked(query.Origins.Count + index),
                    property.IsColumnNullable(table),
                    property.ClrType);
            }

            query.Models = models;

            return query;
        }
        catch (Exception primary)
        {
            var cleanup = GraphReadCleanup.Capture(query, null);
            GraphReadCleanup.Throw(
                cleanup is null
                    ? primary
                    : MySqlGraphMutationCleanup.Append(query.Frame.Boundary, primary, cleanup));

            throw;
        }
    }

    private static IQueryable<object?[]> ReadQuery(
        IQueryable root,
        ParameterExpression row,
        IReadOnlyList<IProperty> carriers,
        int maximum,
        IProperty? sequence
    )
    {
        IEnumerable<Expression> reads = carriers.Select(property => Expression.Convert(
            MySqlGraphProjection.Property(row, property),
            typeof(object)));

        if (sequence is not null)
        {
            reads = reads.Append(Expression.Convert(MySqlGraphProjection.Property(row, sequence), typeof(object)));
        }

        return MySqlGraphSourceQuery
            .Select<object?[]>(
                root,
                Expression.Lambda(Expression.NewArrayInit(typeof(object), reads), row))
            .Take(
                maximum == 0
                    ? 1
                    : maximum);
    }

    /// <summary>Builds a keyless direct projection after the complete ordinary predicates and native order.</summary>
    internal static MySqlGraphDirectQuery Create(
        MySqlGraphMutationScope frame,
        GraphModelDescriptor definition,
        GraphSourceDescriptor source,
        IQueryable ordinaryRoot,
        IReadOnlyList<IProperty> selected,
        int maximum,
        MySqlGraphNativeReadDependency dependency = default,
        MySqlGraphNativeColumnFacts.ProtectedColumns? sourceColumns = null
    ) => CreateCore(
        frame,
        definition,
        source,
        ordinaryRoot,
        selected,
        maximum,
        dependency,
        sourceColumns,
        null);

    private static MySqlGraphDirectQuery CreateCore(
        MySqlGraphMutationScope frame,
        GraphModelDescriptor definition,
        GraphSourceDescriptor source,
        IQueryable ordinaryRoot,
        IReadOnlyList<IProperty> selected,
        int maximum,
        MySqlGraphNativeReadDependency dependency,
        MySqlGraphNativeColumnFacts.ProtectedColumns? sourceColumns,
        MySqlGraphWriterSourceQuery.BoundRoot.CurrentView? currentView
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maximum);
        Validate(frame, definition, source, ordinaryRoot);
        dependency.RequireCurrent(frame, definition);
        currentView?.RequireCurrent(frame, definition, source);
        frame.Execution.Retain(1);

        try
        {
            var locator = MySqlGraphSourceQuery.Locator(source);
            var required = selected
                .Concat(locator)
                .ToHashSet(ReferenceEqualityComparer.Instance);

            var fields = GraphWorksetDescriptor
                .NativeReadFields(definition, source)
                .Where(field => required.Contains(field.Origin))
                .ToArray();

            var layout = RawLayout.Create(source, fields, selected);
            var table = Table(source);
            var metadata = (IEntityType)layout.Carriers[0].DeclaringType;
            IQueryable raw;

            if (currentView is null)
            {
                var sql = Select(
                    frame,
                    table,
                    fields
                        .Select(field =>
                            (field.Origin.GetColumnName(table)!, field.Carrier.Name))
                        .Distinct());

                raw = MySqlGraphSourceQuery.SqlRoot(frame.Lease.Context, metadata, sql, []);
            }
            else
            {
                var parameters = new List<MySqlGraphParameter>();
                var sql = currentView.CarrierSql(parameters, fields);
                raw = MySqlGraphSourceQuery.SqlRoot(
                    frame.Lease.Context,
                    metadata,
                    sql,
                    MySqlGraphSourceQuery.NativeParameters(frame.Lease, parameters));
            }

            var address = Expression.Parameter(raw.ElementType, "nativeAddress");
            var original = Expression.Parameter(ordinaryRoot.ElementType, "ordinarySource");
            var match = Match(source, fields, original, address);
            raw = MySqlGraphSourceQuery.Where(
                raw,
                Expression.Lambda(
                    MySqlGraphSourceQuery.Any(
                        ordinaryRoot,
                        Expression.Lambda(match, original)),
                    address));

            var ordered = locator
                .Select(property => fields.Single(field => ReferenceEquals(field.Origin, property))
                    .Carrier)
                .ToArray();

            raw = MySqlGraphSourceQuery.Ordered(raw, ordered);
            var query = ReadQuery(raw, address, layout.Carriers, maximum, null);
            var result = new MySqlGraphDirectQuery(
                frame,
                definition,
                source,
                query,
                layout.Origins,
                layout.Properties,
                layout.UseOrdinals,
                maximum,
                dependency,
                sourceColumns,
                currentView);

            result.RequireSourceColumns();

            return result;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(MySqlGraphMutationCleanup.Release(frame.Boundary, frame.Execution, 1, primary));

            throw;
        }
    }

    /// <summary>Prepares the closed query with its actual parameters and bounded native access path.</summary>
    internal DbCommand CreateDbCommand()
    {
        Frame.Validate(Frame.Execution.CancellationToken);
        RequireDependency();
        RequireSourceColumns();
        var command = Query.CreateDbCommand();

        try
        {
            var helper = Frame.Lease.Context.GetService<ISqlGenerationHelper>();
            var alias = helper.DelimitIdentifier("wire");
            var modelAlias = helper.DelimitIdentifier("model");
            var sql = new StringBuilder("SELECT ");

            for (var index = 0; index < Origins.Count; index++)
            {
                if (index != 0)
                {
                    sql.Append(", ");
                }

                var origin = Origins[index];
                var column = $$"""{{alias}}.{{helper.DelimitIdentifier(origin.ExpectedName)}}""";
                sql
                    .Append(
                        origin.Kind switch
                        {
                            Carrier.Int64 => IntegralWireSql(column, unsigned: false),
                            Carrier.Native when origin.WireType == typeof(long) =>
                                IntegralWireSql(column, unsigned: false),
                            Carrier.Native when origin.WireType == typeof(ulong) =>
                                IntegralWireSql(column, unsigned: true),
                            Carrier.Text => $$"""CONCAT({{column}}, '')""",
                            _ => column,
                        })
                    .Append(" AS ")
                    .Append(helper.DelimitIdentifier(origin.ExpectedName));
            }

            if (StageSequence is { } stageSequence)
            {
                sql
                    .Append(", CAST(")
                    .Append(alias)
                    .Append('.')
                    .Append(helper.DelimitIdentifier(stageSequence.Name))
                    .Append(" AS SIGNED) AS ")
                    .Append(helper.DelimitIdentifier(stageSequence.Name));
            }

            var table = Table(Source);

            // WHY: Append model projections in captured layout order so native scalar columns match their expected
            // names.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var modelIndex = 0; modelIndex < Models.Count; modelIndex++)
            {
                var model = Models[modelIndex];

                sql
                    .Append(", ")
                    .Append(modelAlias)
                    .Append('.')
                    .Append(helper.DelimitIdentifier(model.Property.GetColumnName(table)!))
                    .Append(" AS ")
                    .Append(helper.DelimitIdentifier(model.ExpectedName));
            }

            // WHY: Newlines keep a trailing query-tag comment inside the closed inner statement.
            // Wire functions never replace its raw locator predicates, order or finite limit.
            sql
                .Append(" FROM (\n")
                .Append(command.CommandText)
                .Append("\n) AS ")
                .Append(alias);

            var locator = MySqlGraphSourceQuery.Locator(Source);

            if (Models.Count != 0)
            {
                // WHY: The inner protected PK match proves optional-dependent presence. EF uses
                // that same presence mask for shared properties; its unshared properties are direct.
                // The complete native PK join therefore preserves their original admitted values.
                sql
                    .Append(" INNER JOIN ")
                    .Append(helper.DelimitIdentifier(table.Name, table.Schema))
                    .Append(" AS ")
                    .Append(modelAlias)
                    .Append(" ON ");

                for (var index = 0; index < locator.Count; index++)
                {
                    if (index != 0)
                    {
                        sql.Append(" AND ");
                    }

                    var use = Index(locator[index]);
                    sql
                        .Append(modelAlias)
                        .Append('.')
                        .Append(
                            helper.DelimitIdentifier(
                                locator[index]
                                    .GetColumnName(table)!))
                        .Append(" = ")
                        .Append(alias)
                        .Append('.')
                        .Append(helper.DelimitIdentifier(Origins[UseOrdinals[use]].ExpectedName));
                }
            }

            sql.Append(" ORDER BY ");

            if (StageSequence is { } sequence)
            {
                sql
                    .Append(alias)
                    .Append('.')
                    .Append(helper.DelimitIdentifier(sequence.Name));
            }
            else
            {
                for (var index = 0; index < locator.Count; index++)
                {
                    if (index != 0)
                    {
                        sql.Append(", ");
                    }

                    var use = Index(locator[index]);
                    sql
                        .Append(alias)
                        .Append('.')
                        .Append(helper.DelimitIdentifier(Origins[UseOrdinals[use]].ExpectedName));
                }
            }

            if (Models.Count != 0
                && CurrentView is { } current)
            {
                sql.Append(
                    current.Locking is MySqlGraphWriterLock.Update
                        ? " FOR UPDATE"
                        : " LOCK IN SHARE MODE");
            }

            command.CommandText = sql.ToString();
            RequireDependency();
            RequireSourceColumns();
            Frame.Validate(Frame.Execution.CancellationToken);

            return command;
        }
        catch (Exception primary)
        {
            var cleanup = GraphReadCleanup.Capture(command, null);
            GraphReadCleanup.Throw(
                cleanup is null
                    ? primary
                    : MySqlGraphMutationCleanup.Append(Frame.Boundary, primary, cleanup));

            throw;
        }
    }

    /// <summary>Checks borrowed point lineage independently of this preparation owner's disposal.</summary>
    internal void RequireDependency()
    {
        _dependency.RequireCurrent(Frame, Definition);
        CurrentView?.RequireCurrent(Frame, Definition, Source);

        if (ObservedRelation is { } observed)
        {
            observed.RequireCurrent(Frame, Definition);

            if (!ReferenceEquals(observed.Layout.Source, Source)
                || StageSequence is null
                || Models.Count != 0)
            {
                throw Invalid("A staged native read lost its actual source, sequence or raw-only projection.");
            }

            var domains = observed.Domains;

            // WHY: Require each selected copied field against the same observed stage and native domain owner.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var propertyIndex = 0; propertyIndex < Properties.Count; propertyIndex++)
            {
                var property = Properties[propertyIndex];

                var field = observed.Layout.Fields.Single(value => ReferenceEquals(value.Origin, property));
                _ = domains.RequireField(
                    Frame,
                    observed.Binding,
                    domains.Table,
                    observed.Layout,
                    property,
                    field.Carrier);
            }
        }
    }

    /// <summary>Checks borrowed native column facts without extending their actual source lifetime.</summary>
    internal void RequireSourceColumns()
    {
        if (SourceColumns is not { } columns)
        {
            return;
        }

        // WHY: Require native columns for binary candidates in the captured raw-origin layout.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var originIndex = 0; originIndex < Origins.Count; originIndex++)
        {
            var origin = Origins[originIndex];

            if (MySqlGraphNativeBinaryCarrier.IsCandidate(origin.Property))
            {
                columns.RequireSource(Frame, Definition, Source, origin.Property);
            }
        }
    }

    private int Index(
        IProperty property
    )
    {
        for (var index = 0; index < Properties.Count; index++)
        {
            if (ReferenceEquals(Properties[index], property))
            {
                return index;
            }
        }

        throw Invalid("A closed native projection lost one complete locator coordinate.");
    }

    /// <summary>Retains every integral bit and fixes the original result's 64-bit width.</summary>
    internal static string IntegralWireSql(
        string expression,
        bool unsigned
    )
    {
        // WHY: MariaDB chooses integer CAST metadata from operand precision. The exact decimal
        // envelope preserves all 64-bit integers while fixing that width before native extraction.
        return $$"""
            CAST(CAST({{expression}} AS DECIMAL(20,0)) AS {{
                (unsigned
                    ? "UNSIGNED"
                    : "SIGNED")
            }})
            """;
    }

    internal static (Carrier Kind, Type Wire) Wire(
        IProperty property
    )
    {
        var mapping = property.GetRelationalTypeMapping();
        var unsigned = mapping.DbType is DbType.Byte or DbType.UInt16 or DbType.UInt32 or DbType.UInt64;
        var provider = mapping.Converter?.ProviderClrType ?? mapping.ClrType;
        provider = Nullable.GetUnderlyingType(provider) ?? provider;

        return MySqlGraphIdentityFacts.ScalarTypeNameBase(mapping) switch
        {
            "tinyint" or "bool" or "boolean" => (Carrier.Int64, typeof(long)),
            "smallint" => (Carrier.Native, unsigned
                ? typeof(ushort)
                : typeof(short)),
            "mediumint" or "int" or "integer" => (Carrier.Native, unsigned
                ? typeof(uint)
                : typeof(int)),
            "bigint" => (Carrier.Native, unsigned
                ? typeof(ulong)
                : typeof(long)),
            "decimal" or "numeric" => (Carrier.Native, typeof(decimal)),
            "char"
                or "varchar"
                or "tinytext"
                or "text"
                or "mediumtext"
                or "longtext"
                or "enum"
                or "set"
                or "json"
                or "uuid" => (Carrier.Text, typeof(string)),
            "binary" or "varbinary" or "tinyblob" or "blob" or "mediumblob" or "longblob" =>
                (Carrier.Native, provider == typeof(Guid)
                    ? typeof(Guid)
                    : typeof(byte[])),
            "date" or "datetime" or "timestamp" => (Carrier.Native, typeof(DateTime)),
            "time" => (Carrier.Native, typeof(TimeSpan)),
            "float" => (Carrier.Native, typeof(float)),
            "double" => (Carrier.Native, typeof(double)),
            "bit" => (Carrier.Native, typeof(ulong)),
            _ => throw Invalid("The actual native source field has no closed wire carrier qualification."),
        };
    }

    private static void Validate(
        MySqlGraphMutationScope frame,
        GraphModelDescriptor definition,
        GraphSourceDescriptor source,
        IQueryable ordinaryRoot
    )
    {
        frame.Validate(frame.Execution.CancellationToken);

        if (ordinaryRoot.ElementType != source.Metadata.ClrType
            || !ReferenceEquals(definition.Workset.Model, frame.Lease.Context.Model)
            || !ReferenceEquals(source.Metadata.Model, frame.Lease.Context.Model)
            || definition.Sources.All(candidate => !ReferenceEquals(candidate, source)))
        {
            throw Invalid("A direct source query requires its actual definition, ordinary root and current model.");
        }
    }

    private static StoreObjectIdentifier Table(
        GraphSourceDescriptor source
    )
    {
        var tables = MySqlGraphIdentityFacts
            .PhysicalTables(source.Metadata)
            .ToArray();

        return tables.Length == 1
            ? tables[0]
            : throw Invalid("A direct source query requires one actual qualified physical source table.");
    }

    private static string Select(
        MySqlGraphMutationScope frame,
        StoreObjectIdentifier table,
        IEnumerable<(string Column, string Alias)> fields
    )
    {
        var helper = frame.Lease.Context.GetService<ISqlGenerationHelper>();

        return MySqlGraphSourceQuery.SqlRootLiteral(
            $$"""
            SELECT {{
                string.Join(
                    ", ",
                    fields.Select(field =>
                        $$"""
                        p.{{helper.DelimitIdentifier(field.Column)}} AS
                         {{helper.DelimitIdentifier(field.Alias)}}
                        """))
            }} FROM {{
                helper.DelimitIdentifier(table.Name, table.Schema)
            }} AS p
            """);
    }

    private static Expression Match(
        GraphSourceDescriptor source,
        IReadOnlyList<GraphWorksetDescriptor.AddressField> fields,
        Expression original,
        Expression address
    )
    {
        Expression match = Expression.Constant(true);

        var locatorProperties = MySqlGraphSourceQuery.Locator(source);

        // WHY: Fold locator and copied-carrier equalities in physical key order without changing query composition.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var propertyIndex = 0; propertyIndex < locatorProperties.Count; propertyIndex++)
        {
            var property = locatorProperties[propertyIndex];

            var carrier = fields.Single(field => ReferenceEquals(field.Origin, property))
                .Carrier;

            match = Expression.AndAlso(
                match,
                MySqlGraphProjection.Equal(
                    MySqlGraphProjection.Property(original, property),
                    MySqlGraphProjection.Property(address, carrier)));
        }

        return match;
    }

    /// <summary>Validates native points before exposing ordinary typed source correspondence.</summary>
    internal static async ValueTask<PointRelation> PointsAsync(
        MySqlGraphMutationScope frame,
        GraphModelDescriptor definition,
        GraphSourceDescriptor source,
        MySqlGraphOrdinarySourceRead.Page page,
        IQueryable ordinaryRoot,
        CancellationToken cancellationToken,
        MySqlGraphNativeReadDependency dependency = default
    ) => await PointsCoreAsync(
            frame,
            definition,
            source,
            page,
            ordinaryRoot,
            dependency,
            null,
            cancellationToken)
        .ConfigureAwait(false);

    /// <summary>Validates actual current page points without consulting an ordinary transaction snapshot.</summary>
    internal static ValueTask<PointRelation> PointsCurrentAsync(
        MySqlGraphWriteProtection.CurrentPage page,
        CancellationToken cancellationToken
    )
    {
        var view = page.CurrentView;
        view.RequireCurrent();

        return PointsCoreAsync(
            view.Frame,
            view.Definition,
            view.Source,
            page.NativePage,
            page.Root.CurrentQuery(),
            page.Root.Dependency,
            view,
            cancellationToken);
    }

    private static async ValueTask<PointRelation> PointsCoreAsync(
        MySqlGraphMutationScope frame,
        GraphModelDescriptor definition,
        GraphSourceDescriptor source,
        MySqlGraphOrdinarySourceRead.Page page,
        IQueryable ordinaryRoot,
        MySqlGraphNativeReadDependency dependency,
        MySqlGraphWriterSourceQuery.BoundRoot.CurrentView? currentView,
        CancellationToken cancellationToken
    )
    {
        Validate(frame, definition, source, ordinaryRoot);
        page.RequireCurrent(frame, source);
        dependency.RequireCurrent(frame, definition);
        currentView?.RequireCurrent(frame, definition, source);
        var locator = MySqlGraphSourceQuery.Locator(source);
        var retained = checked(1L + (long)page.Count * locator.Count);
        frame.Execution.Retain(retained);
        PointRelation? relation = null;

        try
        {
            var fields = GraphWorksetDescriptor.AddressFields(definition, source);
            var metadata = (IEntityType)fields[0].Carrier.DeclaringType;
            var sequence = metadata.FindProperty("Sequence")
                ?? throw Invalid("A native point carrier lost its operational page sequence.");

            var table = Table(source);
            var helper = frame.Lease.Context.GetService<ISqlGenerationHelper>();
            var parameters = new List<MySqlGraphParameter>();
            var currentSql = currentView?.CarrierSql(parameters);
            var predicates = new string[page.Count];

            string Column(
                IProperty property
            ) => $$"""
                p.{{
                    MySqlGraphSourceQuery.SqlRootLiteral(
                        helper.DelimitIdentifier(
                            currentView is null
                                ? property.GetColumnName(table)!
                                : fields.Single(field => ReferenceEquals(field.Origin, property))
                                    .Carrier.Name))
                }}
                """;

            for (var row = 0; row < page.Count; row++)
            {
                frame.Execution.Checkpoint(cancellationToken);
                var parts = new string[locator.Count];

                for (var component = 0; component < locator.Count; component++)
                {
                    var property = locator[component];
                    var name = "doka_point_"
                        + row.ToString(CultureInfo.InvariantCulture)
                        + "_"
                        + component.ToString(CultureInfo.InvariantCulture);

                    // WHY: Nested native relations can rename these same parameters during EF preparation.
                    // Indexed placeholders bind each use to EF's actual name after that uniquification.
                    var placeholder = $$"""{{{parameters.Count.ToString(CultureInfo.InvariantCulture)}}}""";
                    parameters.Add(
                        page
                            .ProviderOperand(row, property)
                            .Parameter(property, name));

                    parts[component] = $$"""{{Column(property)}} = {{placeholder}}""";
                }

                predicates[row] = $$"""({{string.Join(" AND ", parts)}})""";
            }

            var sql = new StringBuilder("SELECT CAST(CASE ");

            for (var index = 0; index < predicates.Length; index++)
            {
                sql
                    .Append("WHEN ")
                    .Append(predicates[index])
                    .Append(" THEN ")
                    .Append(index.ToString(CultureInfo.InvariantCulture))
                    .Append(' ');
            }

            sql
                .Append("ELSE -1 END AS SIGNED) AS ")
                .Append(
                    MySqlGraphSourceQuery.SqlRootLiteral(helper.DelimitIdentifier(sequence.Name)));

            // WHY: Append original locator columns and their copied aliases in physical key order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var propertyIndex = 0; propertyIndex < locator.Count; propertyIndex++)
            {
                var property = locator[propertyIndex];

                var carrier = fields.Single(field => ReferenceEquals(field.Origin, property))
                    .Carrier;

                sql
                    .Append(", ")
                    .Append(Column(property))
                    .Append(" AS ")
                    .Append(
                        MySqlGraphSourceQuery.SqlRootLiteral(
                            helper.DelimitIdentifier(carrier.Name)));
            }

            if (currentSql is null)
            {
                sql
                    .Append(" FROM ")
                    .Append(
                        MySqlGraphSourceQuery.SqlRootLiteral(
                            helper.DelimitIdentifier(table.Name, table.Schema)));
            }
            else
            {
                // WHY: The genuine nonpositional carrier retains the captured scope and locking read.
                // A plain locator SELECT would consult the host's older repeatable-read snapshot.
                sql
                    .Append(" FROM (\n")
                    .Append(currentSql)
                    .Append("\n)");
            }

            sql
                .Append(" AS p WHERE ")
                .AppendJoin(" OR ", predicates);

            var nativeParameters = MySqlGraphSourceQuery.NativeParameters(frame.Lease, parameters);
            var addresses = MySqlGraphSourceQuery.SqlRoot(
                frame.Lease.Context,
                metadata,
                sql.ToString(),
                nativeParameters);

            relation = new PointRelation(
                frame,
                definition,
                source,
                page,
                ordinaryRoot,
                addresses,
                fields,
                sequence,
                nativeParameters,
                retained,
                dependency,
                currentView);

            await relation
                .ValidateAsync(cancellationToken)
                .ConfigureAwait(false);

            return relation;
        }
        catch (Exception primary)
        {
            if (relation is null)
            {
                GraphReadCleanup.Throw(
                    MySqlGraphMutationCleanup.Release(
                        frame.Boundary,
                        frame.Execution,
                        retained,
                        primary));
            }
            else
            {
                var cleanup = GraphReadCleanup.Capture(relation, null);
                GraphReadCleanup.Throw(
                    cleanup is null
                        ? primary
                        : MySqlGraphMutationCleanup.Append(frame.Boundary, primary, cleanup));
            }

            throw;
        }
    }

    private static GraphQueryException Invalid(
        string message
    ) => new(GraphQueryFailureReason.QualificationUndetermined, message);

    /// <summary>Names only the fixed native wire projections consumed by the sealed reader.</summary>
    internal enum Carrier { Native, Int64, Text }

    /// <summary>Retains every physical column's origin separately from its final wire transport.</summary>
    internal sealed record Origin(
        IProperty Property,
        StoreObjectIdentifier Table,
        string Column,
        string ExpectedName,
        int Ordinal,
        Carrier Kind,
        Type WireType,
        RelationalTypeMapping TransportMapping,
        bool IsNullable
    );

    /// <summary>Describes one untransformed model slot without granting native operand authority.</summary>
    internal sealed record ModelOrigin(
        IProperty Property,
        string ExpectedName,
        int Ordinal,
        bool SqlNullable,
        Type ModelType
    );

    private sealed record RawLayout(
        Origin[] Origins,
        IProperty[] Properties,
        int[] UseOrdinals,
        IProperty[] Carriers
    )
    {
        internal static RawLayout Create(
            GraphSourceDescriptor source,
            IReadOnlyList<GraphWorksetDescriptor.AddressField> fields,
            IReadOnlyList<IProperty> selected
        )
        {
            var properties = selected
                .Concat(MySqlGraphSourceQuery.Locator(source))
                .Distinct()
                .ToArray();

            var table = Table(source);
            var columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var origins = new List<Origin>();
            var carriers = new List<IProperty>();
            var useOrdinals = new int[properties.Length];

            for (var index = 0; index < properties.Length; index++)
            {
                var property = properties[index];
                var field = fields.SingleOrDefault(value => ReferenceEquals(value.Origin, property))
                    ?? throw Invalid("A native source projection lacks its exact consumed query-only carrier.");

                var column = property.GetColumnName(table)
                    ?? throw Invalid("A native source projection lost its qualified physical column.");

                if (!columns.TryGetValue(column, out var ordinal))
                {
                    ordinal = origins.Count;
                    columns.Add(column, ordinal);
                    var (kind, wire) = Wire(property);
                    origins.Add(
                        new Origin(
                            property,
                            table,
                            column,
                            field.Carrier.Name,
                            ordinal,
                            kind,
                            wire,
                            MySqlGraphNativeScalarMapping.Create(property, wire),
                            property.IsColumnNullable(table)));

                    carriers.Add(field.Carrier);
                }

                useOrdinals[index] = ordinal;
            }

            return new RawLayout(origins
                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray(), properties, useOrdinals, carriers
                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray());
        }
    }

    /// <summary>Owns native point parameters and borrows exactly one genuine source page.</summary>
    internal sealed class PointRelation : IDisposable
    {
        private readonly IQueryable _addresses;
        private readonly MySqlGraphWriterSourceQuery.BoundRoot.CurrentView? _currentView;
        private readonly MySqlGraphNativeReadDependency _dependency;
        private readonly IReadOnlyList<GraphWorksetDescriptor.AddressField> _fields;
        private readonly MySqlGraphOrdinarySourceRead.Page _page;
        private readonly object[] _parameters;
        private readonly long _retained;
        private readonly IProperty _sequence;
        private IQueryable? _query;
        private bool _validated;

        internal PointRelation(
            MySqlGraphMutationScope frame,
            GraphModelDescriptor definition,
            GraphSourceDescriptor source,
            MySqlGraphOrdinarySourceRead.Page page,
            IQueryable ordinaryRoot,
            IQueryable addresses,
            IReadOnlyList<GraphWorksetDescriptor.AddressField> fields,
            IProperty sequence,
            object[] parameters,
            long retained,
            MySqlGraphNativeReadDependency dependency,
            MySqlGraphWriterSourceQuery.BoundRoot.CurrentView? currentView
        )
        {
            Frame = frame;
            Definition = definition;
            Source = source;
            _dependency = dependency;
            _currentView = currentView;
            _page = page;
            _addresses = addresses;
            _fields = fields;
            _sequence = sequence;
            _parameters = parameters;
            _retained = retained;
            var original = Expression.Parameter(ordinaryRoot.ElementType, "pointSource");
            var address = Expression.Parameter(addresses.ElementType, "pointAddress");
            _query = MySqlGraphSourceQuery.Where(
                ordinaryRoot,
                Expression.Lambda(
                    MySqlGraphSourceQuery.Any(
                        addresses,
                        Expression.Lambda(
                            Match(source, fields, original, address),
                            address)),
                    original));
        }

        internal MySqlGraphMutationScope Frame { get; }

        internal GraphModelDescriptor Definition { get; }

        internal GraphSourceDescriptor Source { get; }

        internal int ExpectedCount => _page.Count;
        internal string SequenceName => _sequence.Name;

        /// <summary>Gets full ordinary membership restricted by the already validated native point relation.</summary>
        internal IQueryable Query
        {
            get
            {
                RequirePublished();

                return _query!;
            }
        }

        /// <summary>Releases point snapshots independently of the borrowed native and typed page owners.</summary>
        public void Dispose()
        {
            if (_query is null)
            {
                return;
            }

            _query = null;
            Array.Clear(_parameters);
            Frame.Execution.Release(_retained);
        }

        /// <summary>Prepares only the bounded operational sequence for the original native reader.</summary>
        internal DbCommand CreateValidationCommand()
        {
            RequireCurrent();
            var address = Expression.Parameter(_addresses.ElementType, "pointSequence");
            var ordered = MySqlGraphSourceQuery.Ordered(_addresses, [_sequence]);
            var selected = MySqlGraphSourceQuery.Select<long>(
                ordered,
                Expression.Lambda(
                    MySqlGraphProjection.Property(address, _sequence),
                    address));

            return selected
                .Take(checked(_page.Count + 1))
                .CreateDbCommand();
        }

        internal async ValueTask ValidateAsync(
            CancellationToken cancellationToken
        )
        {
            await MySqlGraphOrdinarySourceRead
                .ValidatePointsAsync(this, cancellationToken)
                .ConfigureAwait(false);

            RequireCurrent();
            _validated = true;
            var original = Expression.Parameter(_query!.ElementType, "validatedPoint");
            _query = MySqlGraphSourceQuery.Ordered(_query, Expression.Lambda(Ordinal(original), original));
        }

        /// <summary>Projects the unique bounded ordinal without re-encoding any observed model value.</summary>
        internal Expression Ordinal(
            Expression original
        )
        {
            RequirePublished();

            if (original.Type != Source.Metadata.ClrType)
            {
                throw Invalid("A native page ordinal requires its actual source row type.");
            }

            var address = Expression.Parameter(_addresses.ElementType, "ordinalAddress");
            var matched = MySqlGraphSourceQuery.Where(
                _addresses,
                Expression.Lambda(
                    Match(Source, _fields, original, address),
                    address));

            return Expression.Convert(
                MySqlGraphSourceQuery.First(
                    matched,
                    Expression.Lambda(
                        MySqlGraphProjection.Property(address, _sequence),
                        address)),
                typeof(int));
        }

        internal void RequireCurrent()
        {
            ObjectDisposedException.ThrowIf(_query is null, this);
            _page.RequireCurrent(Frame, Source);
            _dependency.RequireCurrent(Frame, Definition);
            _currentView?.RequireCurrent(Frame, Definition, Source);
        }

        /// <summary>Requires a published point origin from this exact live frame and selected definition.</summary>
        internal void RequireCurrent(
            MySqlGraphMutationScope frame,
            GraphModelDescriptor definition
        )
        {
            RequirePublished();

            if (!ReferenceEquals(frame, Frame)
                || !ReferenceEquals(definition, Definition))
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    "A point dependency requires its actual current frame and selected model definition.");
            }
        }

        private void RequirePublished()
        {
            RequireCurrent();

            if (!_validated)
            {
                throw Invalid("A native point relation must be validated before ordinary projection.");
            }
        }
    }
}
