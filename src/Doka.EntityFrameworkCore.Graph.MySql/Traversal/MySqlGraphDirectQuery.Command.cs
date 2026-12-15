namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphDirectQuery
{
    /// <summary>Prepares the closed query with its actual parameters and bounded native access path.</summary>
    /// <param name="mariaDb">Whether the actual server of this frame reported the MariaDB family.</param>
    internal DbCommand CreateDbCommand(
        bool mariaDb
    )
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
            var sql = new StringBuilder();
            var semijoin = mariaDb && HasUnsignedAboveSignedRange(command.Parameters)

                // WHY: MariaDB 10.11.19, 11.4.13, 11.8.9 and 12.3.3 return no row for a key above 2^63 when an EXISTS
                // over derived tables nests a filtered derived table, a shape owner-membership reads produce:
                // SELECT COUNT(*) FROM (SELECT id AS L0 FROM s WHERE id = 18000000000000000001) d WHERE EXISTS (
                // SELECT 1 FROM (SELECT id FROM s WHERE id = 18000000000000000001) d0 WHERE EXISTS (SELECT 1 FROM (
                // SELECT id FROM s WHERE (1=1)) d1 WHERE d0.id = d1.id) AND d0.id = d.L0) with s.id BIGINT UNSIGNED
                // returns 0 instead of 1 ("Impossible WHERE noticed after reading const tables"); the same shape with
                // 9000000000 returns 1, and MySQL 8.4.13 and 9.7.4 return 1 for both. With semijoin=off MariaDB
                // returns the correct row. The switch is limited to commands that bind such a value because on
                // MariaDB 10.11.19 it turns the ordinary wire read's primary-key point access into a materialized
                // full scan. SET STATEMENT confines it to this one statement and leaves the Host session unchanged.
                // https://mariadb.com/kb/en/set-statement/
                // https://mariadb.com/kb/en/optimizer-switch/
                ? "optimizer_switch='semijoin=off'"
                : null;

            sql.Append("SELECT ");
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

            // WHY: Pages continue after the last key of the previous page. A truncated order would skip rows between them.
            command.CommandText = MySqlGraphExactSort.Apply(sql.ToString(), mariaDb, semijoin);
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

    private static bool HasUnsignedAboveSignedRange(
        DbParameterCollection parameters
    )
    {
        // WHY: HasUnsignedAboveSignedRange stops at the first bound value above the signed 64-bit range.
        // ReSharper disable once LoopCanBeConvertedToQuery
        foreach (DbParameter parameter in parameters)
        {
            if (parameter.Value is ulong and > long.MaxValue)
            {
                return true;
            }
        }

        return false;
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
                        Carrier.Native when origin.WireType == typeof(long) => IntegralWireSql(column, unsigned: false),
                        Carrier.Native when origin.WireType == typeof(ulong) => IntegralWireSql(column, unsigned: true),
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
                var name = helper.DelimitIdentifier(Origins[UseOrdinals[use]].ExpectedName);

                if (MySqlGraphIdentityFacts.UsesLabelOrder(locator[index]))
                {
                    sql.Append(MySqlGraphIdentityFacts.LocatorSql(locator[index], $$"""{{alias}}.{{name}}"""));
                }
                else
                {
                    sql
                        .Append(alias)
                        .Append('.')
                        .Append(name);
                }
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
