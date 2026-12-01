namespace Doka.EntityFrameworkCore.Graph;

/// <summary>
/// Resolves native population identity before returning stable canonical keys to in-memory algorithms.
/// </summary>
internal sealed partial class GraphRelationalIdentityResolution<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly DbContext _context;
    private readonly GraphSourceDescriptor[] _instances;
    private readonly GraphSourceDescriptor[] _nodes;
    private readonly GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> _request;
    private GraphRelationalNativeGraphDomains? _nativeDomains;
    private Func<GraphSourceDescriptor, Expression, Expression>? _temporalAdmission;

    internal GraphRelationalIdentityResolution(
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

    /// <summary>Gets only closed scalar roots owned by this current graph-domain preparation.</summary>
    internal IReadOnlySet<Expression>? NativeDomainRoots => _nativeDomains?.KnownRoots;

    /// <summary>Prepares native virtual text equality before any graph or source membership decision.</summary>
    internal async Task QualifyNativeDomainsAsync(
        GraphRelationalReadSession session,
        GraphRelationalReadPlatform platform,
        CancellationToken cancellationToken
    )
    {
        _nativeDomains ??= await GraphRelationalNativeGraphDomains
            .OpenAsync(
                session,
                _request.Binding.Descriptor,
                _request.Binding.GraphInstance,
                platform,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Adds only an explicitly selected feature population to the same native graph domain.</summary>
    internal async Task QualifyNativeSourceAsync(
        GraphSourceDescriptor source,
        GraphRelationalReadSession session,
        GraphRelationalReadPlatform platform,
        CancellationToken cancellationToken
    )
    {
        if (_nativeDomains is not null)
        {
            await _nativeDomains
                .PrepareSourceAsync(source, cancellationToken)
                .ConfigureAwait(false);
        }
        else if (GraphRelationalNativeGraphDomains.Needs(source))
        {
            _nativeDomains = await GraphRelationalNativeGraphDomains
                .OpenAsync(
                    session,
                    _request.Binding.Descriptor,
                    _request.Binding.GraphInstance,
                    platform,
                    cancellationToken,
                    source)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Resolves inert virtual-domain markers only after the selected source has qualified its view.</summary>
    internal IQueryable BindNativeDomains(
        IQueryable query
    ) => _nativeDomains is null
        ? query
        : GraphRelationalNativeGraphDomains.Bind(query, _nativeDomains);

    internal void UseTemporalAdmission(
        Func<GraphSourceDescriptor, Expression, Expression> admission
    ) => _temporalAdmission = admission;
}
