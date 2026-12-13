namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Initializes membership independently of optional source or target operands.</summary>
    internal async ValueTask<MySqlGraphSession> InitializeAsync(
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        var session = await SessionAsync(execution, cancellationToken)
            .ConfigureAwait(false);

        await session
            .RuntimeFacts
            .EnsureTransactionalAsync(session, Identity.ConsumedEntities(), cancellationToken)
            .ConfigureAwait(false);

        await Identity
            .RequireGraphAsync(session, cancellationToken)
            .ConfigureAwait(false);

        await InitializeTemporalAsync(session, cancellationToken)
            .ConfigureAwait(false);

        return session;
    }

    private async Task InitializeTemporalAsync(
        MySqlGraphSession session,
        CancellationToken cancellationToken
    )
    {
        if (_request.AsOfUtc is not null
            && _temporal is null)
        {
            _temporal = await MySqlGraphTemporalAdmission<TGraphKey, TNodeKey, TEdgeKey>
                .OpenAsync(
                    _request,
                    this,
                    session,
                    cancellationToken)
                .ConfigureAwait(false);

            Identity.UseTemporalAdmission(_temporal.Predicate);

            if (!session.RuntimeFacts.IsMariaDb
                && _temporal.UsesNodeTable)
            {
                Identity.UseTemporalPairAdmission(_temporal.EndpointMask);
            }
        }
    }

    /// <summary>Qualifies derived reads only when an actual traversal needs edge candidates.</summary>
    internal async ValueTask<MySqlGraphAdjacencyRead?> AdjacencyAsync(
        CancellationToken cancellationToken
    )
    {
        if (_request.Binding.Descriptor.Adjacency is null)
        {
            return null;
        }

        var session = _session
            ?? throw new InvalidOperationException("Adjacency requires the initialized operation session.");

        if (!_adjacencyEligibilityKnown)
        {
            _adjacencyEligible = await GraphDerivedReadEligibility
                .CanUseAsync(
                    _request.Binding.HostBinding,
                    session.Execution,
                    cancellationToken)
                .ConfigureAwait(false);

            _adjacencyEligibilityKnown = true;
        }

        if (!_adjacencyEligible)
        {
            return null;
        }

        return _adjacency ??= await MySqlGraphAdjacencyRead
            .OpenAsync(
                session,
                _request.Binding.GraphInstance,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Checks only real consumed metadata; successful construction does not certify native translation.
    /// </summary>
    internal static void ValidateShape(
        GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> request
    )
    {
        request.Binding.Validate();
        var descriptor = request.Binding.Descriptor;
        var nodes = descriptor
            .Sources
            .Where(source => source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
            .ToArray();

        if (nodes.Length == 0)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "Structural execution requires a mapped node population.");
        }

        // WHY: ValidateShape checks descriptor.Sources in stored order and stops at the first invalid coordinate.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < descriptor.Sources.Count; index++)
        {
            var source = descriptor.Sources[index];

            if (source.Kind is not (GraphSourceKind.Instance
                or GraphSourceKind.Node
                or GraphSourceKind.HostNode
                or GraphSourceKind.Edge))
            {
                continue;
            }

            if (source.Kind is not GraphSourceKind.Instance)
            {
                _ = MySqlGraphSourceQuery.Locator(source);
            }

            if (source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode
                && source.Key?.Read is null)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.UnsupportedCombination,
                    "The node population has no complete canonical key projection.");
            }

            if (source.Kind is GraphSourceKind.Edge)
            {
                if (source.SourceKey is null
                    || source.TargetKey is null
                    || (descriptor.IsMultigraph && source.Key?.Read is null))
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.UnsupportedCombination,
                        "The edge source has no complete native identity or endpoint binding.");
                }

                foreach (var endpoint in new[] { source.SourceKey, source.TargetKey })
                {
                    if (endpoint.BindingKind is GraphEndpointBindingKind.PrincipalJoin
                        && (endpoint.PrincipalSourcePath is null
                            || endpoint.DependentForeignKey.Count == 0
                            || endpoint.DependentForeignKey.Count != endpoint.PrincipalKey.Count))
                    {
                        throw new GraphQueryException(
                            GraphQueryFailureReason.QualificationUndetermined,
                            "The joined endpoint lacks its qualified physical and canonical principal tuples.");
                    }
                }
            }
        }
    }

    /// <summary>
    /// Returns the already initialized session without opening, reopening or transferring its ownership.
    /// </summary>
    /// <remarks>The coordinator resolves every required operand before borrowing the session for worksets.</remarks>
    internal MySqlGraphSession GetInitializedSession(
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _request.Binding.Validate();
        var session = _session
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "Initialize the graph read source before requesting its native session.");

        if (!ReferenceEquals(session.Execution, execution))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "A native graph source cannot be reused by another logical execution.");
        }

        session.Validate(cancellationToken);

        return session;
    }

    /// <summary>Acquires native ownership lazily after the core has started its one actual execution clock.</summary>
    private async ValueTask<MySqlGraphSession> SessionAsync(
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _request.Binding.Validate();

        if (_session is not null)
        {
            var current = GetInitializedSession(execution, cancellationToken);

            if (_request.AsOfUtc is not null
                && _temporal is null)
            {
                await current
                    .RuntimeFacts
                    .EnsureTransactionalAsync(
                        current,
                        Identity.ConsumedEntities(),
                        cancellationToken)
                    .ConfigureAwait(false);

                await Identity
                    .RequireGraphAsync(current, cancellationToken)
                    .ConfigureAwait(false);
            }

            await InitializeTemporalAsync(current, cancellationToken)
                .ConfigureAwait(false);

            return current;
        }

        var session = await MySqlGraphSession
            .OpenAsync(
                _request.Binding.HostBinding,
                execution,
                true,
                cancellationToken)
            .ConfigureAwait(false);

        try
        {
            await session
                .RuntimeFacts
                .EnsureTransactionalAsync(
                    session,
                    Identity.ConsumedEntities(),
                    cancellationToken)
                .ConfigureAwait(false);

            await Identity
                .RequireGraphAsync(session, cancellationToken)
                .ConfigureAwait(false);

            _session = session;
            await InitializeTemporalAsync(session, cancellationToken)
                .ConfigureAwait(false);

            return session;
        }
        catch (Exception primary)
        {
            _session = null;

            try
            {
                await session
                    .DisposeAsync()
                    .ConfigureAwait(false);
            }
            catch (Exception cleanup)
            {
                throw new AggregateException(primary, cleanup);
            }

            throw;
        }
    }
}
