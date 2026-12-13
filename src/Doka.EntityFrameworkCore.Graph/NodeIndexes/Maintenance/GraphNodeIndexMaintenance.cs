namespace Doka.EntityFrameworkCore.Graph;

/// <summary>
/// Dispatches configured live-index work to its complete mapped types inside the existing write session.
/// </summary>
internal static class GraphNodeIndexMaintenance
{
    private static readonly ConditionalWeakTable<GraphModelDescriptor, Dispatch> s_dispatches = new();

    internal static Task PublishAsync(
        GraphBinding binding,
        GraphNodeIndexDescriptor index,
        GraphInstanceKey graphKey,
        GraphRelationalReadSession session,
        CancellationToken cancellationToken
    )
    {
        binding.ValidateReferenceAddress();
        session.Validate(session.Execution, cancellationToken);

        if (index.Visibility is not GraphNodeIndexVisibility.Synchronous)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "Fixed index generations cannot enter implicit synchronous maintenance.");
        }

        return s_dispatches
            .GetValue(binding.Descriptor, static definition => new Dispatch(definition))
            .Publish(binding, index, graphKey, session, ending: false, cancellationToken);
    }

    internal static Task EndAsync(
        GraphBinding binding,
        GraphNodeIndexDescriptor index,
        GraphInstanceKey graphKey,
        GraphRelationalReadSession session,
        CancellationToken cancellationToken
    )
    {
        binding.ValidateReferenceAddress();
        session.Validate(session.Execution, cancellationToken);

        return s_dispatches
            .GetValue(binding.Descriptor, static definition => new Dispatch(definition))
            .Publish(binding, index, graphKey, session, ending: true, cancellationToken);
    }

    [UsedImplicitly]
    private static async Task PublishTypedAsync<TGraphKey, TNodeKey, TSortKey>(
        GraphBinding host,
        GraphNodeIndexDescriptor index,
        GraphInstanceKey graphKey,
        GraphRelationalReadSession session,
        bool ending,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
    {
        var execution = new GraphExecutionBinding<TGraphKey>(
            host,
            new GraphReference<TGraphKey>(host.ReferenceDomain, graphKey.Require<TGraphKey>()),
            null);

        var binding =
            new GraphNodeIndexBinding<TGraphKey, TNodeKey>(execution, index.Name, index.Kind, index.SortKeyType);

        GraphNodeIndexStoredGeneration? active = null;

        if (index.Storage is GraphNodeIndexStorage.Process)
        {
            var slot = GraphNodeIndexProcessOwner<TGraphKey, TNodeKey>.Get(binding);

            if (ending)
            {
                if (index.RevisionOwner is not null)
                {
                    await new GraphNodeIndexRevision<TGraphKey, TNodeKey>(binding, session)
                        .DropAsync(cancellationToken)
                        .ConfigureAwait(false);
                }

                GraphNodeIndexProcessOwner<TGraphKey, TNodeKey>.Clear(binding, session);

                return;
            }

            var revision = new GraphNodeIndexRevision<TGraphKey, TNodeKey>(binding, session);

            // WHY: Advance a previously activated owner even when this context has no process payload;
            // other scoped readers must detect its stale cache after a write from a different Host context.
            if (await revision
                    .AdvanceAsync(cancellationToken)
                    .ConfigureAwait(false) is null
                || slot.Generation is null)
            {
                return;
            }
        }
        else
        {
            var store = new GraphNodeIndexGenerationStore<TNodeKey>(host, index, graphKey, session);

            if (ending)
            {
                await store
                    .DropAsync(cancellationToken)
                    .ConfigureAwait(false);

                return;
            }

            // WHY: Reuse the protected activation proof as the compare-and-swap predecessor.
            active = await store
                .ReadActiveAsync(cancellationToken)
                .ConfigureAwait(false);

            if (active is null)
            {
                // WHY: A mapped index is not an instruction to activate one during an ordinary Host save.
                return;
            }
        }

        if (index.Kind is GraphNodeIndexKind.Kd)
        {
            using var published = await GraphNodeIndexGenerationBuilder<TGraphKey, TNodeKey>
                .BuildKdAsync(binding, session, active, cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            using var published = await GraphNodeIndexGenerationBuilder<TGraphKey, TNodeKey>
                .BuildOrderedAsync<TSortKey>(
                    binding,
                    session,
                    active,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private sealed class Dispatch
    {
        private readonly Dictionary<GraphNodeIndexDescriptor,
            Func<GraphBinding, GraphNodeIndexDescriptor, GraphInstanceKey, GraphRelationalReadSession,
                bool, CancellationToken, Task>> _publishers = new();

        internal Dispatch(
            GraphModelDescriptor definition
        )
        {
            var method = typeof(GraphNodeIndexMaintenance).GetMethod(
                    nameof(PublishTypedAsync),
                    BindingFlags.Static | BindingFlags.NonPublic)
                ?? throw new InvalidOperationException("The typed node-index maintenance factory is missing.");

            // WHY: Close only already validated model types once; no input text is resolved as a CLR type.
            foreach (var index in definition.NodeIndexes)
            {
                var typed = method.MakeGenericMethod(
                    definition.GraphKeyType,
                    definition.NodeKeyType,
                    index.SortKeyType ?? typeof(long));

                _publishers.Add(
                    index,
                    typed.CreateDelegate<Func<GraphBinding, GraphNodeIndexDescriptor,
                        GraphInstanceKey, GraphRelationalReadSession, bool, CancellationToken, Task>>());
            }
        }

        internal Task Publish(
            GraphBinding binding,
            GraphNodeIndexDescriptor index,
            GraphInstanceKey graphKey,
            GraphRelationalReadSession session,
            bool ending,
            CancellationToken cancellationToken
        ) => _publishers[index](binding, index, graphKey, session, ending, cancellationToken);
    }
}
