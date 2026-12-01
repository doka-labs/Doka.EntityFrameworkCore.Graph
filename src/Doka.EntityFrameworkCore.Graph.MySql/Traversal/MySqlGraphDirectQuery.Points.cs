namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphDirectQuery
{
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

            List<MySqlGraphParameter> parameters = [];
            var sql = PointSql(
                frame,
                page,
                locator,
                SingleTable(source),
                fields,
                sequence,
                currentView,
                parameters,
                cancellationToken);

            var nativeParameters = MySqlGraphSourceQuery.NativeParameters(frame.Lease, parameters);
            var addresses = MySqlGraphSourceQuery.SqlRoot(
                frame.Lease.Context,
                metadata,
                sql,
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

    /// <summary>Renders the bounded point lookup that maps each page row to its exact native locator.</summary>
    private static string PointSql(
        MySqlGraphMutationScope frame,
        MySqlGraphOrdinarySourceRead.Page page,
        IReadOnlyList<IProperty> locator,
        StoreObjectIdentifier table,
        IReadOnlyList<GraphWorksetDescriptor.AddressField> fields,
        IProperty sequence,
        MySqlGraphWriterSourceQuery.BoundRoot.CurrentView? currentView,
        List<MySqlGraphParameter> parameters,
        CancellationToken cancellationToken
    )
    {
        var helper = frame.Lease.Context.GetService<ISqlGenerationHelper>();
        var currentSql = currentView?.CarrierSql(parameters);
        var current = currentView is not null;
        var predicates = PointPredicates(
            frame,
            page,
            locator,
            helper,
            table,
            fields,
            current,
            parameters,
            cancellationToken);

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
                .Append(PointColumnSql(helper, table, fields, current, property))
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

        return sql.ToString();
    }

    /// <summary>Binds one placeholder per locator component and page row; returns one predicate per row.</summary>
    private static string[] PointPredicates(
        MySqlGraphMutationScope frame,
        MySqlGraphOrdinarySourceRead.Page page,
        IReadOnlyList<IProperty> locator,
        ISqlGenerationHelper helper,
        StoreObjectIdentifier table,
        IReadOnlyList<GraphWorksetDescriptor.AddressField> fields,
        bool current,
        List<MySqlGraphParameter> parameters,
        CancellationToken cancellationToken
    )
    {
        var predicates = new string[page.Count];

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

                parts[component] =
                    $$"""{{PointColumnSql(helper, table, fields, current, property)}} = {{placeholder}}""";
            }

            predicates[row] = $$"""({{string.Join(" AND ", parts)}})""";
        }

        return predicates;
    }

    private static string PointColumnSql(
        ISqlGenerationHelper helper,
        StoreObjectIdentifier table,
        IReadOnlyList<GraphWorksetDescriptor.AddressField> fields,
        bool current,
        IProperty property
    ) => $$"""
        p.{{
            MySqlGraphSourceQuery.SqlRootLiteral(
                helper.DelimitIdentifier(
                    current
                        ? fields.Single(field => ReferenceEquals(field.Origin, property))
                            .Carrier.Name
                        : property.GetColumnName(table)!))
        }}
        """;
}
