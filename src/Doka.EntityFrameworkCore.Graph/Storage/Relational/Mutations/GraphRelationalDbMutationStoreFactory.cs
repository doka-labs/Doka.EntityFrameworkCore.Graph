namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Acquires native provider resources for the common protected row writer.</summary>
internal sealed class GraphRelationalDbMutationStoreFactory : GraphRelationalMutationStoreFactory
{
    private readonly GraphRelationalMutationDialect _dialect;
    private readonly GraphRelationalReadPlatform _platform;

    public GraphRelationalDbMutationStoreFactory(
        GraphRelationalReadPlatform platform,
        GraphRelationalMutationDialect dialect
    )
    {
        _platform = platform;
        _dialect = dialect;
    }

    internal override string ProviderName => _dialect.ProviderName;

    internal override GraphRelationalMutationBoundary CreateBoundary() => new Boundary(this);

    internal override async ValueTask<GraphRelationalMutationStore> OpenAsync(
        GraphBinding binding,
        GraphInstanceKey graphKey,
        GraphExecutionScope execution,
        GraphRelationalMutationBoundary boundary,
        CancellationToken cancellationToken
    )
    {
        if (boundary is not Boundary native
            || !ReferenceEquals(native.Factory, this)
            || !StringComparer.Ordinal.Equals(binding.Descriptor.ProviderName, ProviderName))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.ProviderMismatch,
                "A mutation requires its actual provider's original evidence owner.");
        }

        var session = await _platform
            .OpenSessionAsync(binding, execution, cancellationToken)
            .ConfigureAwait(false);

        try
        {
            if (session is not GraphRelationalOwnedReadSession owned)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.UnsupportedCombination,
                    "The native mutation backend requires the actual owned relational session lease.");
            }

            var store = new GraphRelationalDbMutationStore(binding, graphKey, owned, _platform, _dialect, native);
            await store
                .InitializeAsync(cancellationToken)
                .ConfigureAwait(false);

            return store;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(
                await GraphReadCleanup
                    .CaptureAsync(session, primary)
                    .ConfigureAwait(false));

            throw;
        }
    }

    /// <summary>Accepts marker and dispatch facts only from the native store created by this factory.</summary>
    internal sealed class Boundary : GraphRelationalMutationBoundary
    {
        private bool _dispatched;

        private bool _markerAttempted;
        private bool _markerQualified;

        public Boundary(
            GraphRelationalDbMutationStoreFactory factory
        )
        {
            Factory = factory;
        }

        internal GraphRelationalDbMutationStoreFactory Factory { get; }
        internal override bool HasQualifiedRollbackMarker => _markerQualified;
        internal override bool MarkerCreationAttempted => _markerAttempted;
        internal override bool EffectsMayHaveDispatched => _dispatched;

        /// <summary>Records entry before native marker execution can fail.</summary>
        internal void BeforeMarker() => _markerAttempted = true;

        /// <summary>Publishes the successfully created private marker.</summary>
        internal void MarkerSucceeded()
        {
            _markerQualified = true;
            MarkerCreated = true;
        }

        /// <summary>Records possible physical dispatch before calling the native producer.</summary>
        internal void BeforeEffect() => _dispatched = true;

        /// <inheritdoc />
        internal override void BeforePrivateEffect() => BeforeEffect();
    }
}
