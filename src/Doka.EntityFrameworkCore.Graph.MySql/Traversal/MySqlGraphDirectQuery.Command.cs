namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphDirectQuery
{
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
            var table = SingleTable(Source);
            AppendColumns(sql, helper, alias, modelAlias, table);

            // WHY: Newlines keep a trailing query-tag comment inside the closed inner statement.
            // Wire functions never replace its raw locator predicates, order or finite limit.
            sql
                .Append(" FROM (\n")
                .Append(command.CommandText)
                .Append("\n) AS ")
                .Append(alias);

            var locator = MySqlGraphSourceQuery.Locator(Source);

            AppendModelJoin(sql, helper, alias, modelAlias, table, locator);

            AppendOrder(sql, helper, alias, locator);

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

    private void AppendColumns(
        StringBuilder sql,
        ISqlGenerationHelper helper,
        string alias,
        string modelAlias,
        StoreObjectIdentifier table
    )
    {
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
    }

    private void AppendModelJoin(
        StringBuilder sql,
        ISqlGenerationHelper helper,
        string alias,
        string modelAlias,
        StoreObjectIdentifier table,
        IReadOnlyList<IProperty> locator
    )
    {
        if (Models.Count == 0)
        {
            return;
        }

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

    private void AppendOrder(
        StringBuilder sql,
        ISqlGenerationHelper helper,
        string alias,
        IReadOnlyList<IProperty> locator
    )
    {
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
}
