namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Shapes independent endpoint flags without duplicating their native paired admission scalar.</summary>
internal static class MySqlGraphEdgeRowProjection<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private static readonly ConstructorInfo s_simple = typeof(MySqlGraphEdgeRow<TNodeKey>)
        .GetConstructors()
        .Single();

    private static readonly ConstructorInfo s_multi = typeof(MySqlGraphEdgeRow<TNodeKey, TEdgeKey>)
        .GetConstructors()
        .Single();

    private static readonly MethodInfo s_maskedSimple =
        typeof(MySqlGraphEdgeRowProjection<TGraphKey, TNodeKey, TEdgeKey>)
            .GetMethod(nameof(Simple), BindingFlags.Static | BindingFlags.NonPublic)!;

    private static readonly MethodInfo s_maskedMulti =
        typeof(MySqlGraphEdgeRowProjection<TGraphKey, TNodeKey, TEdgeKey>)
            .GetMethod(nameof(Multigraph), BindingFlags.Static | BindingFlags.NonPublic)!;

    /// <summary>Retains the original row type and transport while decoding a paired scalar only after SQL.</summary>
    internal static Expression Build(
        bool multigraph,
        MySqlGraphIdentityResolution<TGraphKey, TNodeKey, TEdgeKey>.EndpointProjection from,
        MySqlGraphIdentityResolution<TGraphKey, TNodeKey, TEdgeKey>.EndpointProjection to,
        Expression key,
        Expression kind,
        Expression admitted,
        Expression? mask
    )
    {
        var arguments = new List<Expression>
        {
            from.Key,
            to.Key,
        };

        if (multigraph)
        {
            arguments.Add(key);
        }

        arguments.AddRange([kind, from.Exists, to.Exists]);

        if (mask is not null)
        {
            arguments.AddRange([mask, admitted, from.Claims, to.Claims]);

            // WHY: A final client shaper receives one scalar; spelling two SQL bit tests would duplicate its subquery.
            return Expression.Call(
                multigraph
                    ? s_maskedMulti
                    : s_maskedSimple,
                arguments);
        }

        arguments.AddRange([from.Admitted, to.Admitted, admitted, from.Claims, to.Claims]);

        return Expression.New(
            multigraph
                ? s_multi
                : s_simple,
            arguments);
    }

    private static MySqlGraphEdgeRow<TNodeKey> Simple(
        TNodeKey source,
        TNodeKey target,
        EdgeKind kind,
        bool sourceExists,
        bool targetExists,
        int mask,
        bool admitted,
        int sourceClaims,
        int targetClaims
    ) =>
        new(
            source,
            target,
            kind,
            sourceExists,
            targetExists,
            GraphEndpointAdmissionMask.Source(mask),
            GraphEndpointAdmissionMask.Target(mask),
            admitted,
            sourceClaims,
            targetClaims);

    private static MySqlGraphEdgeRow<TNodeKey, TEdgeKey> Multigraph(
        TNodeKey source,
        TNodeKey target,
        TEdgeKey key,
        EdgeKind kind,
        bool sourceExists,
        bool targetExists,
        int mask,
        bool admitted,
        int sourceClaims,
        int targetClaims
    ) =>
        new(
            source,
            target,
            key,
            kind,
            sourceExists,
            targetExists,
            GraphEndpointAdmissionMask.Source(mask),
            GraphEndpointAdmissionMask.Target(mask),
            admitted,
            sourceClaims,
            targetClaims);
}
