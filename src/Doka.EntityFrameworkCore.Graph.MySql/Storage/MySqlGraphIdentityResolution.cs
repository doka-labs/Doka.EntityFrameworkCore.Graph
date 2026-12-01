namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>
/// Resolves native population identity before returning stable canonical keys to in-memory algorithms.
/// </summary>
internal sealed partial class MySqlGraphIdentityResolution<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly DbContext _context;
    private readonly GraphSourceDescriptor[] _instances;
    private readonly GraphSourceDescriptor[] _nodes;
    private readonly GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> _request;
    private Func<GraphSourceDescriptor, IQueryable>? _currentRoots;
    private Func<GraphSourceDescriptor, Expression, Expression>? _temporalAdmission;
    private Func<GraphSourceDescriptor, Expression, Expression, Expression, Expression>? _temporalPairAdmission;

    internal MySqlGraphIdentityResolution(
        GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> request
    )
    {
        _request = request;
        _context = request.Binding.Context;
        _nodes = request
            .Binding
            .Descriptor
            .Sources
            .Where(source => source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        _instances = request
            .Binding
            .Descriptor
            .Sources
            .Where(source => source.Kind is GraphSourceKind.Instance)

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    internal IReadOnlyList<GraphSourceDescriptor> Nodes => _nodes;

    /// <summary>Consumes actual prepared locking roots supplied by the same mutation owner.</summary>
    internal void UseCurrentRoots(
        Func<GraphSourceDescriptor, IQueryable> roots
    ) => _currentRoots = roots;

    internal void UseTemporalAdmission(
        Func<GraphSourceDescriptor, Expression, Expression> admission
    ) => _temporalAdmission = admission;

    /// <summary>Combines paired temporal membership without opening one TEMP relation twice.</summary>
    internal void UseTemporalPairAdmission(
        Func<GraphSourceDescriptor, Expression, Expression, Expression, Expression> admission
    ) => _temporalPairAdmission = admission;
}
