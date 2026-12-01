namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Uses native physical addresses without exporting any host source predicate into SQL.</summary>
internal sealed partial class MySqlGraphAddressQuery : IDisposable
{
    private static readonly ConditionalWeakTable<GraphSourceDescriptor, Qualification> s_qualifications = new();

    private static readonly MethodInfo s_nativeGreaterThan = typeof(GraphPagingQuery).GetMethod(
        nameof(GraphPagingQuery.NativeGreaterThan),
        BindingFlags.Static | BindingFlags.NonPublic)!;

    private readonly MySqlGraphWriterSourceQuery.BoundRoot? _currentRoot;
    private readonly MySqlGraphSession _session;
    private readonly Shape _shape;

    private readonly GraphSourceDescriptor _source;

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private object?[]? _after;
    private long _sequence;

    private MySqlGraphAddressQuery(
        MySqlGraphSession session,
        GraphSourceDescriptor source,
        Shape shape,
        MySqlGraphWriterSourceQuery.BoundRoot? currentRoot
    )
    {
        _session = session;
        _source = source;
        _shape = shape;
        _currentRoot = currentRoot;
    }

    /// <summary>Releases the single position and all referenced key values on source advance or cleanup.</summary>
    public void Dispose()
    {
        if (_after is not { } position)
        {
            return;
        }

        _after = null;
        Array.Clear(position);
        _session.Execution.Release(1);
    }

    /// <summary>Selects seek only when captured native metadata proves the complete ordered address.</summary>
    internal static MySqlGraphAddressQuery? Bind(
        MySqlGraphSession session,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot? currentRoot = null
    )
    {
        if (session.MutationOwner is not null
            && currentRoot is null)
        {
            return null;
        }

        var qualified = s_qualifications.GetValue(source, key => new Qualification(Qualify(session.Descriptor, key)));

        return qualified.Value is { } shape
            ? new MySqlGraphAddressQuery(session, source, shape, currentRoot)
            : null;
    }

    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    /// <summary>Restricts the ordinary host root by complete physical equality before its final page limit.</summary>
    internal IQueryable Direct(
        IQueryable source
    )
    {
        List<MySqlGraphParameter> parameters = [];
        var sql = $$"""{{Select("0")}} FROM {{From(parameters)}} AS {{Quote("p")}}""";

        if (_after is not null)
        {
            sql += $$""" WHERE {{After(parameters)}}""";
        }

        var original = Expression.Parameter(source.ElementType, "original");
        var address = Expression.Parameter(typeof(Dictionary<string, object>), "address");
        var match = Match(original, address);
        var root = Root(sql, parameters);

        return MySqlGraphSourceQuery.Where(
            source,
            Expression.Lambda(MySqlGraphSourceQuery.Any(root, Expression.Lambda(match, address)), original));
    }

    private sealed record Qualification(Shape? Value);
}
