namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class MySqlGraphEdgeWriter
{
    internal static ValueTask<IMySqlGraphHostEdgeBefore?> CaptureHostBeforeAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphWriteProtection.ProtectedRow before,
        CancellationToken cancellationToken
    ) => MySqlGraphMutationGroup.Find(protection.Binding)
        ?.HostPublisher is { } publisher
        ? publisher.CaptureHostBeforeAsync(protection, before, cancellationToken)
        : ValueTask.FromResult<IMySqlGraphHostEdgeBefore?>(null);

    // WHY: Returns the ValueTask of the IMySqlGraphHostChangePublisher contract unchanged.
    internal static ValueTask PublishHostChangeAsync(
        MySqlGraphWriteProtection protection,
        IMySqlGraphHostEdgeBefore? before,
        MySqlGraphWriteProtection.ProtectedRow? current,
        CancellationToken cancellationToken
    ) => MySqlGraphMutationGroup.Find(protection.Binding)
        ?.HostPublisher is { } publisher
        ? publisher.PublishHostChangeAsync(protection, before, current, cancellationToken)
        : ValueTask.CompletedTask;

    internal static async ValueTask<IMySqlGraphHostEdgeBefore?>
        CaptureHostBeforeAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphMutationBinding<TGraphKey> binding,
            MySqlGraphWriteProtection protection,
            MySqlGraphWriteProtection.ProtectedRow before,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        if (before.Source.Kind is not GraphSourceKind.Edge
            || !await HostScopeMatchesAsync(binding, protection, cancellationToken)
                .ConfigureAwait(false))
        {
            return null;
        }

        var reference = await ReferenceAsync<TGraphKey, TNodeKey, TEdgeKey>(
                binding,
                protection,
                before,
                cancellationToken)
            .ConfigureAwait(false);

        return new HostEdgeBefore<TGraphKey, TNodeKey, TEdgeKey>(protection, before, reference);
    }

    internal static async Task PublishHostChangeAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        MySqlGraphWriteProtection protection,
        IMySqlGraphHostEdgeBefore? before,
        MySqlGraphWriteProtection.ProtectedRow? current,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        if (!await HostScopeMatchesAsync(binding, protection, cancellationToken)
            .ConfigureAwait(false))
        {
            return;
        }

        var previous = Previous<TGraphKey, TNodeKey, TEdgeKey>(before, protection);

        if (current is null)
        {
            if (previous is not null)
            {
                await PublishAsync(
                        protection,
                        GraphDirectEdgeChangeKind.Removed,
                        previous.Reference,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            return;
        }

        if (current.Source.Kind is not GraphSourceKind.Edge)
        {
            throw Invalid("A direct original event requires its actual edge source.");
        }

        var reference = await ReferenceAsync<TGraphKey, TNodeKey, TEdgeKey>(
                binding,
                protection,
                current,
                cancellationToken)
            .ConfigureAwait(false);

        if (previous is null)
        {
            await PublishAsync(
                    protection,
                    GraphDirectEdgeChangeKind.Added,
                    reference,
                    cancellationToken)
                .ConfigureAwait(false);

            return;
        }

        if (!await HostStructureMatchesAsync(binding, protection, previous, current, reference, cancellationToken)
            .ConfigureAwait(false))
        {
            await PublishAsync(
                    protection,
                    GraphDirectEdgeChangeKind.Removed,
                    previous.Reference,
                    cancellationToken)
                .ConfigureAwait(false);

            await PublishAsync(
                    protection,
                    GraphDirectEdgeChangeKind.Added,
                    reference,
                    cancellationToken)
                .ConfigureAwait(false);

            return;
        }

        var data = DataProperties(current.Source);

        if (!await HostPropertiesMatchAsync(protection, previous.Row, current, data, cancellationToken)
            .ConfigureAwait(false))
        {
            await PublishAsync(
                    protection,
                    GraphDirectEdgeChangeKind.DataChanged,
                    reference,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    // WHY: Returns the ValueTask of the IMySqlGraphDirectEffects contract unchanged.
    private static ValueTask PublishAsync<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphWriteProtection protection,
        GraphDirectEdgeChangeKind kind,
        EdgeReference<TGraphKey, TNodeKey, TEdgeKey> edge,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => MySqlGraphMutationGroup.Record(
        protection.Frame,
        new GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>(0, kind, edge),
        operationCancellationToken: cancellationToken);

    private static HostEdgeBefore<TGraphKey, TNodeKey, TEdgeKey>? Previous<TGraphKey, TNodeKey, TEdgeKey>(
        IMySqlGraphHostEdgeBefore? before,
        MySqlGraphWriteProtection protection
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var previous = before as HostEdgeBefore<TGraphKey, TNodeKey, TEdgeKey>;

        if (before is not null
            && (previous is null || !ReferenceEquals(previous.Protection, protection)))
        {
            throw Invalid("A Host direct event belongs to another actual typed protection owner.");
        }

        return previous;
    }

    private static IProperty[] DataProperties(
        GraphSourceDescriptor source
    ) => source
        .Roles
        .Where(role => role.Kind is GraphRoleKind.DataAssignment)
        .SelectMany(role => role.Properties)
        .Select(property => property.Metadata)
        .Distinct()
        .ToArray();

    private static async ValueTask<bool> HostStructureMatchesAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        MySqlGraphWriteProtection protection,
        HostEdgeBefore<TGraphKey, TNodeKey, TEdgeKey> before,
        MySqlGraphWriteProtection.ProtectedRow current,
        EdgeReference<TGraphKey, TNodeKey, TEdgeKey> reference,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        if (!ReferenceEquals(before.Row.Source, current.Source)
            || before.Reference.Kind != reference.Kind)
        {
            return false;
        }

        if (binding.Descriptor.IsMultigraph
            && !await HostPropertiesMatchAsync(
                    protection,
                    before.Row,
                    current,
                    current.Source.Key!
                        .Properties
                        .Select(property => property.Metadata)

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray(),
                    cancellationToken)
                .ConfigureAwait(false))
        {
            return false;
        }

        var nodes = MySqlGraphWorksetModelPolicy.NodeKey(binding.Descriptor);
        var forward = await EqualAsync(
                    before.Reference.Source,
                    reference.Source,
                    operationCancellationToken: cancellationToken)
                .ConfigureAwait(false)
            && await EqualAsync(
                    before.Reference.Target,
                    reference.Target,
                    operationCancellationToken: cancellationToken)
                .ConfigureAwait(false);

        return forward
            || (reference.Kind is EdgeKind.Undirected
                && await EqualAsync(
                        before.Reference.Source,
                        reference.Target,
                        operationCancellationToken: cancellationToken)
                    .ConfigureAwait(false)
                && await EqualAsync(
                        before.Reference.Target,
                        reference.Source,
                        operationCancellationToken: cancellationToken)
                    .ConfigureAwait(false));

        async ValueTask<bool> EqualAsync(
            TNodeKey left,
            TNodeKey right,
            CancellationToken operationCancellationToken
        ) => await MySqlGraphNativeLiteralEquality
                .CompareKeysAsync(
                    protection.Frame,
                    nodes,
                    MySqlGraphProjection.Split(nodes, left),
                    MySqlGraphProjection.Split(nodes, right),
                    operationCancellationToken)
                .ConfigureAwait(false)
            == 0;
    }

    private static async ValueTask<bool> HostPropertiesMatchAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphWriteProtection.ProtectedRow before,
        MySqlGraphWriteProtection.ProtectedRow current,
        IProperty[] properties,
        CancellationToken cancellationToken
    )
    {
        foreach (var property in properties)
        {
            if (!await MySqlGraphVersions
                .SameMappedAsync(
                    protection,
                    property,
                    before.NativeValue(property),
                    current.NativeValue(property),
                    cancellationToken)
                .ConfigureAwait(false))
            {
                return false;
            }
        }

        return true;
    }

    internal static async ValueTask<bool> HostScopeMatchesAsync<TGraphKey>(
        GraphMutationBinding<TGraphKey> binding,
        MySqlGraphWriteProtection protection,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
    {
        if (!ReferenceEquals(binding.Descriptor, protection.Descriptor))
        {
            return false;
        }

        var key = binding
            .Descriptor
            .Sources
            .Select(source => source.GraphKey)
            .FirstOrDefault(value => value is not null);

        if (key is not null)
        {
            return await MySqlGraphNativeLiteralEquality
                    .CompareKeysAsync(
                        protection.Frame,
                        key,
                        MySqlGraphProjection.Split(key, binding.Graph.Key),
                        protection.GraphKey.Split(key),
                        cancellationToken)
                    .ConfigureAwait(false)
                == 0;
        }

        var native = binding.Descriptor.NativeFacts?.FixedInstanceKey;
        var mapping = native?.Mapping
            ?? binding
                .Context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(TGraphKey))
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "A requested fixed-instance direct result requires its actual native scalar identity profile.");

        return await MySqlGraphNativeLiteralEquality
            .MatchMappedAsync(
                protection.Frame,
                mapping,
                native?.Collation,
                binding.Graph.Key,
                protection.GraphKey.UntypedValue,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private sealed record HostEdgeBefore<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphWriteProtection Protection,
        MySqlGraphWriteProtection.ProtectedRow Row,
        EdgeReference<TGraphKey, TNodeKey, TEdgeKey> Reference
    ) : IMySqlGraphHostEdgeBefore
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;
}
