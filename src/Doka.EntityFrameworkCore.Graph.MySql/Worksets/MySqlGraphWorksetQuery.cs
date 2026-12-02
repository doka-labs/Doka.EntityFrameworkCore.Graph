namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Composes ordinary EF source roots with a closed typed frontier portion.</summary>
internal static partial class MySqlGraphWorksetQuery
{
    internal static IGraphEdgeCursor<TNodeKey, TEdgeKey> OpenEdges<TGraphKey, TNodeKey, TEdgeKey>(
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
        MySqlGraphSession session,
        GraphWorkset<TNodeKey> workset,
        GraphWorksetPortion<TNodeKey> portion,
        GraphTraversalDirection direction
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => new Cursor<TGraphKey, TNodeKey, TEdgeKey>(
        request,
        source,
        session,
        Native(session, workset),
        portion,
        direction);

    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    private static IQueryable<Dictionary<string, object>> CurrentRoot<TNodeKey>(
        MySqlGraphSession session,
        GraphWorkset<TNodeKey> workset,
        GraphWorksetPortion<TNodeKey> portion
    )
        where TNodeKey : notnull
    {
        var native = Native(session, workset);
        var first = portion.FirstSequence;
        var last = portion.LastSequence;

        return native
            .Root(native.CurrentTable)
            .Where(row => EF.Property<long>(row, "Sequence") >= first
                && EF.Property<long>(row, "Sequence") <= last);
    }

    private static MySqlGraphWorkset<TNodeKey> Native<TNodeKey>(
        MySqlGraphSession session,
        GraphWorkset<TNodeKey> workset
    )
        where TNodeKey : notnull
    {
        if (workset is not MySqlGraphWorkset<TNodeKey> native
            || !ReferenceEquals(native.Session, session))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "The frontier belongs to another native graph operation.");
        }

        return native;
    }
}
