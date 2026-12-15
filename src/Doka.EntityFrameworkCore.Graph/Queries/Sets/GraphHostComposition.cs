namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Confines borrowed query roots to the two inputs of a Host composition.</summary>
internal sealed class GraphHostComposition : ExpressionVisitor
{
    private readonly ParameterExpression _graph;
    private readonly ParameterExpression _host;
    private bool _composing;
    private bool _foundHost;
    private int _graphReferences;
    private Expression? _parent;

    private GraphHostComposition(
        LambdaExpression compose
    )
    {
        _host = compose.Parameters[0];
        _graph = compose.Parameters[1];
    }

    /// <summary>Checks ownership at description time before opening or exposing any workspace.</summary>
    internal static int CountGraphReferences(
        Expression source,
        LambdaExpression compose
    )
    {
        var visitor = new GraphHostComposition(compose);
        visitor.Visit(source);
        visitor._composing = true;
        visitor.Visit(compose.Body);

        if (!visitor._foundHost
            || visitor._graphReferences == 0)
        {
            throw Invalid("The composition must use both its Host and graph inputs.");
        }

        return visitor._graphReferences;
    }

    /// <inheritdoc />
    [return: NotNullIfNotNull(nameof(node))]
    public override Expression? Visit(
        Expression? node
    )
    {
        if (node is null)
        {
            return null;
        }

        if (_composing && typeof(IQueryable).IsAssignableFrom(node.Type))
        {
            RequireOwnedInput(node);
        }

        var previous = _parent;
        _parent = node;
        var result = base.Visit(node);
        _parent = previous;

        return result;
    }

    /// <inheritdoc />
    protected override Expression VisitMethodCall(
        MethodCallExpression node
    )
    {
        if (node.Method.DeclaringType == typeof(EntityFrameworkQueryableExtensions)
            && node.Method.Name is nameof(EntityFrameworkQueryableExtensions.IgnoreQueryFilters)
                or nameof(EntityFrameworkQueryableExtensions.AsTracking))
        {
            throw Invalid("Host composition requires enabled query filters and untracked results.");
        }

        return base.VisitMethodCall(node);
    }

    private void RequireOwnedInput(
        Expression node
    )
    {
        // WHY: Queryable inputs may feed SQL operators, never a result property, captured query
        // factory or client callback which could keep a workspace alive past the terminal.
        if (_parent is not null
            && !IsOperator(_parent))
        {
            throw Invalid("A borrowed query may only be consumed by a Queryable operator.");
        }

        if (node == _host)
        {
            _foundHost = true;
        }
        else if (node == _graph)
        {
            _graphReferences++;
        }
        else if (!IsOperator(node))
        {
            throw Invalid("Use the supplied Host and graph query parameters instead of captured query sources.");
        }
    }

    private static bool IsOperator(
        Expression node
    ) => node is MethodCallExpression call && call.Method.DeclaringType == typeof(Queryable);

    private static GraphQueryException Invalid(
        string message
    ) => new(GraphQueryFailureReason.InvalidRequest, message);
}
