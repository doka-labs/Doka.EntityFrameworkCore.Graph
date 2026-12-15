namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Closes a finite native scalar layout over actual scoped source membership.</summary>
internal sealed partial class MySqlGraphDirectQuery : IDisposable
{
    private readonly MySqlGraphNativeReadDependency _dependency;

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private IQueryable<object?[]>? _query;

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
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
    private IQueryable<object?[]> Query => _query ?? throw new ObjectDisposedException(nameof(MySqlGraphDirectQuery));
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

    /// <summary>Projects one genuine current cursor or page without introducing an ordinary snapshot read.</summary>
    private static MySqlGraphDirectQuery CreateCurrent(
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
            var table = SingleTable(query.Source);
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

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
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
            .Select<object?[]>(root, Expression.Lambda(Expression.NewArrayInit(typeof(object), reads), row))
            .Take(ProbeLimit(maximum));
    }

    // WHY: A zero allowance still needs a one-row existence probe. The reader rejects an actual
    // row before publication, while an empty scope can finish without spending a retained slot.
    private static int ProbeLimit(
        int maximum
    ) => maximum == 0
        ? 1
        : maximum;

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
            var table = SingleTable(source);
            var metadata = (IEntityType)layout.Carriers[0].DeclaringType;
            var covered = currentView?.CoversMembership() is true;
            var raw = CarrierRoot(
                frame,
                table,
                metadata,
                fields,
                currentView,
                covered,
                maximum);

            var address = Expression.Parameter(raw.ElementType, "nativeAddress");
            if (!covered)
            {
                raw = WithinOrdinaryRoot(raw, address, ordinaryRoot, source, fields);
            }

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

    /// <summary>Roots the native carrier rows in the plain table or in the bound current view.</summary>
    private static IQueryable CarrierRoot(
        MySqlGraphMutationScope frame,
        StoreObjectIdentifier table,
        IEntityType metadata,
        GraphWorksetDescriptor.AddressField[] fields,
        MySqlGraphWriterSourceQuery.BoundRoot.CurrentView? currentView,
        bool covered,
        int maximum
    )
    {
        if (currentView is null)
        {
            var tableSql = Select(
                frame,
                table,
                fields
                    .Select(field => (field.Origin.GetColumnName(table)!, field.Carrier.Name))
                    .Distinct());

            return MySqlGraphSourceQuery.SqlRoot(frame.Lease.Context, metadata, tableSql, []);
        }

        List<MySqlGraphParameter> parameters = [];
        var sql = currentView.CarrierSql(
            parameters,
            fields,
            covered
                ? ProbeLimit(maximum)
                : null);

        return MySqlGraphSourceQuery.SqlRoot(
            frame.Lease.Context,
            metadata,
            sql,
            MySqlGraphSourceQuery.NativeParameters(frame.Lease, parameters));
    }

    /// <summary>Keeps only native addresses that match a row of the ordinary source query.</summary>
    private static IQueryable WithinOrdinaryRoot(
        IQueryable raw,
        ParameterExpression address,
        IQueryable ordinaryRoot,
        GraphSourceDescriptor source,
        GraphWorksetDescriptor.AddressField[] fields
    )
    {
        var original = Expression.Parameter(ordinaryRoot.ElementType, "ordinarySource");
        var match = Match(source, fields, original, address);

        return MySqlGraphSourceQuery.Where(
            raw,
            Expression.Lambda(MySqlGraphSourceQuery.Any(ordinaryRoot, Expression.Lambda(match, original)), address));
    }

    private static GraphQueryException Invalid(
        string message
    ) => new(GraphQueryFailureReason.QualificationUndetermined, message);
}
