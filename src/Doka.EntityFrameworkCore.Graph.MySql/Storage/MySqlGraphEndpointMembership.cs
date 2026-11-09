namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Supplies native qualified roots and table facts to the shared endpoint-claim policy.</summary>
internal static class MySqlGraphEndpointMembership
{
    /// <summary>Builds native existence and claim counts from the caller's actual qualified source roots.</summary>
    internal static (Expression Exists, Expression Claims) Bind(
        IReadOnlyList<GraphSourceDescriptor> sources,
        GraphKeyDescriptor endpoint,
        Expression edge,
        Func<GraphSourceDescriptor, IQueryable> rootFactory
    ) => GraphRelationalEndpointMembership.Bind(
        sources,
        endpoint,
        edge,
        rootFactory,
        MySqlGraphPhysicalIdentity.TableSelector);

    /// <summary>Detects a matching canonical claim made by a different complete physical principal.</summary>
    internal static Expression DifferentClaim(
        IReadOnlyList<GraphSourceDescriptor> sources,
        GraphSourceDescriptor anchor,
        Expression row,
        Func<GraphSourceDescriptor, IQueryable> rootFactory
    ) => GraphRelationalEndpointMembership.DifferentClaim(
        sources,
        anchor,
        row,
        rootFactory,
        MySqlGraphPhysicalIdentity.TableSelector);
}
