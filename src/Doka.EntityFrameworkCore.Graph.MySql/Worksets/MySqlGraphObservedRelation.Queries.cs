namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphObservedRelation
{
    /// <summary>Constrains only this actual owned population with genuine mapped native row inputs.</summary>
    internal IQueryable QueryNativeInputs(
        MySqlGraphNativeReadDependency.RowInputs inputs,
        IReadOnlyList<(int Input, IProperty Property)> uses
    )
    {
        inputs.RequireCurrent(Frame, Binding.Descriptor);

        return CreateQuery(inputs, uses);
    }

    /// <summary>Identifies an exact privately produced query root without inferring authority from SQL text.</summary>
    internal static bool TryQueryRoot(
        Expression expression,
        out QueryRoot root
    ) => s_queryRoots.TryGetValue(expression, out root!);

    /// <summary>Projects finite native input tests while retaining every physical row for aggregate counts.</summary>
    internal IQueryable QueryPlan(
        IReadOnlyList<QueryRoot> flags
    )
    {
        if (flags.Count > 2
            || flags.Any(flag => !ReferenceEquals(flag.Relation, this) || flag.Inputs is null))
        {
            throw Invalid("An observed plan requires only its exact direct and canonical native input recipes.");
        }

        return CreateQuery(null, [], flags);
    }

    private IQueryable CreateQuery(
        MySqlGraphNativeReadDependency.RowInputs? inputs,
        IReadOnlyList<(int Input, IProperty Property)> uses,
        IReadOnlyList<QueryRoot>? flags = null
    )
    {
        RequireCurrent(Frame, Binding.Descriptor);
        var sql = Binding.Context.GetService<ISqlGenerationHelper>();
        var carrier = (IEntityType)Layout.Fields[0].Carrier.DeclaringType;
        var sequence = carrier.FindProperty("Sequence")
            ?? throw Invalid("The observed relation lost its actual address sequence carrier.");

        var query = _domains is { } domains
            ? DomainQuery(
                domains,
                sql,
                carrier,
                sequence,
                inputs,
                uses,
                flags)
            : EmptyQuery(sql, carrier, sequence);

        s_queryRoots.Add(query.Expression, new QueryRoot(this, inputs, uses.ToArray()));

        return query;
    }

    /// <summary>Reads this operation's staged observed rows with their two native input-match flags.</summary>
    private IQueryable DomainQuery(
        MySqlGraphNativeColumnFacts.StageDomains domains,
        ISqlGenerationHelper sql,
        IEntityType carrier,
        IProperty sequence,
        MySqlGraphNativeReadDependency.RowInputs? inputs,
        IReadOnlyList<(int Input, IProperty Property)> uses,
        IReadOnlyList<QueryRoot>? flags
    )
    {
        var operation = _installed?.Storage.RowOperationId ?? Layout.OperationId;
        var sequenceProperty = _installed?.Storage.RowSequence ?? Layout.Sequence;
        List<MySqlGraphParameter> parameters =
        [
            new("observedOperation", operation.GetRelationalTypeMapping(), OperationId, false),
        ];

        var matches = new string[2];

        for (var index = 0; index < matches.Length; index++)
        {
            var flag = flags is not null && index < flags.Count
                ? flags[index]
                : null;

            var match = flag?.Inputs is { } native
                ? MySqlGraphSourceQuery.NativeObservedInputSqlRootPredicate(this, native, flag.Uses, parameters)
                : "1 = 1";

            matches[index] = $$"""
                ({{match}}) AS {{
                    sql.DelimitIdentifier("ObservedInputMatch" + index.ToString(CultureInfo.InvariantCulture))
                }}
                """;
        }

        var projection = string.Join(", ", matches);
        var nativeSequence = sql.DelimitIdentifier(sequenceProperty.Name);
        var selectRoot = MySqlGraphSourceQuery.SqlRootLiteral(
            $$"""
            SELECT {{nativeSequence}} AS {{sql.DelimitIdentifier(sequence.Name)}}, {{CarrierColumns(sql)}}
            """);

        var fromRoot = MySqlGraphSourceQuery.SqlRootLiteral(
            $$""" FROM {{domains.Table.Address}} WHERE {{sql.DelimitIdentifier(operation.Name)}} = """);

        var scoped = $$"""
            {{selectRoot}}, {{projection}}{{fromRoot}}{0}
            """;

        if (inputs is not null)
        {
            scoped += $$"""
                 AND ({{
                     MySqlGraphSourceQuery.NativeObservedInputSqlRootPredicate(
                         this,
                         inputs,
                         uses,
                         parameters)
                 }})
                """;
        }

        return MySqlGraphSourceQuery.SqlRoot(
            Binding.Context,
            carrier,
            scoped,
            MySqlGraphSourceQuery.NativeParameters(Frame.Lease, parameters));
    }

    /// <summary>Returns the typed empty relation of a layout without staged observed rows.</summary>
    private IQueryable EmptyQuery(
        ISqlGenerationHelper sql,
        IEntityType carrier,
        IProperty sequence
    )
    {
        var source = new MySqlGraphMutationTable(Layout.Source.Metadata, sql);
        var identifierSql = sql.DelimitIdentifier(sequence.Name);
        var columns = new string[Layout.Fields.Count];

        for (var index = 0; index < columns.Length; index++)
        {
            var field = Layout.Fields[index];
            columns[index] = $$"""
                {{
                    source.Column(field.Origin, "observedSource")
                }} AS {{sql.DelimitIdentifier(field.Carrier.Name)}}
                """;
        }

        var columnSql = string.Join(", ", columns);
        var addressSql = source.Address;
        var empty = $$"""
            SELECT CAST(0 AS SIGNED) AS {{identifierSql}}, {{columnSql}}, TRUE AS
             `ObservedInputMatch0`, TRUE AS `ObservedInputMatch1` FROM {{addressSql}} AS `observedSource`
             WHERE 1 = 0
            """;

        return MySqlGraphSourceQuery.SqlRoot(
            Binding.Context,
            carrier,
            MySqlGraphSourceQuery.SqlRootLiteral(empty),
            []);
    }

    private string CarrierColumns(
        ISqlGenerationHelper sql
    )
    {
        var columns = new string[Layout.Fields.Count];

        for (var index = 0; index < columns.Length; index++)
        {
            columns[index] = sql.DelimitIdentifier(Layout.Fields[index].Carrier.Name);
        }

        return string.Join(", ", columns);
    }

    /// <summary>Retains exact native root provenance and optional original row-input constraints.</summary>
    internal sealed record QueryRoot(
        MySqlGraphObservedRelation Relation,
        MySqlGraphNativeReadDependency.RowInputs? Inputs,
        IReadOnlyList<(int Input, IProperty Property)> Uses
    );
}
