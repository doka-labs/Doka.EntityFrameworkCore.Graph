namespace Doka.EntityFrameworkCore.Graph.MySql;

internal abstract partial class MySqlGraphWorkset<TNodeKey>
{
    internal IQueryable<Dictionary<string, object>> Root(
        string table
    )
    {
        var columnSql = string.Join(
            ", ",
            Columns()
                .Select(Quote));

        var sql = $$"""SELECT {{columnSql}} FROM {{table}} WHERE {{ScopePredicate()}}""";

        return Session
            .Context
            .Set<Dictionary<string, object>>(Session.Descriptor.Workset.NodeEntityName)
            .FromSqlRaw(sql, MySqlGraphSourceQuery.NativeParameters(Session, ScopeParameters()))
            .AsNoTracking();
    }

    internal TNodeKey Compose(
        object?[] components
    ) => _compose(components);

    protected string Quote(
        string identifier
    ) => Session
        .Context
        .GetService<ISqlGenerationHelper>()
        .DelimitIdentifier(identifier);

    protected IReadOnlyList<string> Columns() => s_prefixColumns
        .Concat(_graphParts.Select((_, index) => "G" + index.ToString(CultureInfo.InvariantCulture)))
        .Concat(Key.Components.Select((_, index) => "K" + index.ToString(CultureInfo.InvariantCulture)))
        .ToArray();

    internal IReadOnlyList<MySqlGraphParameter> ScopeParameters(
        string prefix = ""
    )
    {
        List<MySqlGraphParameter> result =
        [
            new(prefix + "op", _row.FindProperty("OperationId")!.GetRelationalTypeMapping(), OperationId, false),
        ];

        // WHY: ScopeParameters appends _graphParts entries directly in their existing traversal order.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < _graphParts.Length; index++)
        {
            result.Add(
                new MySqlGraphParameter(
                    prefix + "g" + index.ToString(CultureInfo.InvariantCulture),
                    _graphKey!.Components[index].NativeMapping!,
                    _graphParts[index],
                    false));
        }

        return result;
    }

    internal string ScopePredicate(
        string? alias = null,
        string prefix = ""
    ) => $$"""
        {{Column("OperationId", alias)}} = @{{prefix}}op{{
            string.Concat(
                _graphParts.Select((_, index) => $$"""
                     AND {{
                         Column("G" + index.ToString(CultureInfo.InvariantCulture), alias)
                     }} = @{{prefix}}g{{
                         index.ToString(CultureInfo.InvariantCulture)
                     }}
                    """))
        }}
        """;

    private string Column(
        string name,
        string? alias = null
    ) => alias is null
        ? Quote(name)
        : Quote(alias) + "." + Quote(name);

    private static Func<object?[], TNodeKey> CreateComposer(
        GraphKeyDescriptor key
    )
    {
        var parts = Expression.Parameter(typeof(object[]), "parts");
        var composed = key.Compose is { } compose
            ? MySqlGraphProjection.Apply(compose, parts)
            : Expression.Convert(Expression.ArrayIndex(parts, Expression.Constant(0)), typeof(TNodeKey));

        return Expression
            .Lambda<Func<object?[], TNodeKey>>(composed, parts)
            .Compile();
    }
}
