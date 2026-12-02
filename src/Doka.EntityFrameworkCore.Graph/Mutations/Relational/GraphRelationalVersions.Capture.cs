namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class GraphRelationalVersions
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    internal static async ValueTask<GraphVersionState> CaptureAsync(
        GraphRelationalMutationStore store,
        GraphVersionRole role,
        GraphSourceKey? ownerKey,
        CancellationToken cancellationToken
    )
    {
        using var owner = role switch
        {
            GraphVersionRole.Instance => await InstanceAsync(store, cancellationToken)
                .ConfigureAwait(false),
            GraphVersionRole.Node when ownerKey is not null => await GraphRelationalMutationRows
                .FindNodeAsync(
                    store,
                    store.GraphKey,
                    ownerKey,
                    cancellationToken)
                .ConfigureAwait(false),
            GraphVersionRole.Edge when ownerKey is not null => await GraphRelationalMutationRows
                .FindAsync(
                    store,
                    store.GraphKey,
                    GraphSourceKind.Edge,
                    ownerKey,
                    cancellationToken)
                .ConfigureAwait(false),
            _ => throw new ArgumentException("A version requires its complete logical owner key."),
        };

        RequireOwner(owner, role);

        var pair = await ProofsAsync(store, owner, role is GraphVersionRole.Instance, cancellationToken)
            .ConfigureAwait(false);

        GraphVersionProof? instanceIncarnation = null;

        if (role is not GraphVersionRole.Instance)
        {
            using var instance = await InstanceAsync(store, cancellationToken)
                .ConfigureAwait(false);

            var instancePair = await ProofsAsync(store, instance, true, cancellationToken, requireVersion: false)
                .ConfigureAwait(false);

            instanceIncarnation = instancePair.Incarnation;
        }

        var graphShape = GraphShape(store);

        var graphValue = owner?.Source.GraphKey is { } actual
            ? await store
                .ReadGraphKeyAsync(owner, actual, cancellationToken)
                .ConfigureAwait(false)
            : store.GraphKey;

        var graph = graphShape is null
            ? []
            : CaptureCoordinates(store, graphShape, graphValue);

        IReadOnlyList<GraphVersionIdentity> logical = [];
        EdgeKind? kind = null;

        if (owner is not null
            && (role is GraphVersionRole.Node
                || (store.Binding.Descriptor.IsMultigraph
                    && role is GraphVersionRole.Edge)))
        {
            logical =
            [
                await IdentityAsync(store, owner, cancellationToken)
                    .ConfigureAwait(false),
            ];
        }
        else if (owner is not null
            && role is GraphVersionRole.Edge)
        {
            var first = await store
                .ReadKeyAsync(owner, owner.Source.SourceKey!, cancellationToken)
                .ConfigureAwait(false);

            var second = await store
                .ReadKeyAsync(owner, owner.Source.TargetKey!, cancellationToken)
                .ConfigureAwait(false);

            using var from = await GraphRelationalMutationExecutor
                .RequiredNodeAsync(
                    store,
                    store.GraphKey,
                    first,
                    cancellationToken)
                .ConfigureAwait(false);

            using var to = await GraphRelationalMutationExecutor
                .RequiredNodeAsync(store, store.GraphKey, second, cancellationToken)
                .ConfigureAwait(false);

            logical =
            [
                await IdentityAsync(store, from, cancellationToken)
                    .ConfigureAwait(false),
                await IdentityAsync(store, to, cancellationToken)
                    .ConfigureAwait(false),
            ];

            kind = await GraphRelationalMutationRows
                .KindAsync(store, owner, cancellationToken)
                .ConfigureAwait(false);
        }

        return new GraphVersionState(
            role,
            store.Binding.ReferenceDomain,
            graph,
            owner?.Source.Path ?? "$instance",
            owner is null
                ? []
                : Address(owner),
            pair.Version
            ?? throw Invalid("The selected owner has no complete version component."),
            pair.Incarnation
            ?? throw Invalid("The selected owner has no complete incarnation component."),
            instanceIncarnation,
            logical,
            kind);
    }

    private static void RequireOwner(
        GraphRelationalMutationRow? owner,
        GraphVersionRole role
    )
    {
        if (owner is null
            && role is not GraphVersionRole.Instance)
        {
            throw new GraphReferenceException(
                role is GraphVersionRole.Edge
                    ? GraphReferenceRole.Edge
                    : GraphReferenceRole.Node,
                "The required optimistic proof owner is absent.");
        }
    }

    private static GraphKeyDescriptor? GraphShape(
        GraphRelationalMutationStore store
    ) => store
        .Binding
        .Descriptor
        .Sources
        .Select(source => source.GraphKey)
        .FirstOrDefault(key => key is not null);

    private static async ValueTask<(GraphVersionProof? Version, GraphVersionProof? Incarnation)> ProofsAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow? owner,
        bool instance,
        CancellationToken cancellationToken,
        bool requireVersion = true
    )
    {
        var version = Mapped(owner, GraphRoleKind.Version);
        var incarnation = Mapped(owner, GraphRoleKind.Incarnation);

        if (owner?.Source.PrivateProofs is not null)
        {
            using var row = await PrivateAsync(store, owner, cancellationToken)
                    .ConfigureAwait(false)
                ?? throw Invalid("Initialize the complete private state before reading optimistic proofs.");

            Read(row);
        }

        if (instance && store.Binding.Descriptor.PrivateInstanceProofs is not null)
        {
            using var row = await PrivateAsync(store, null, cancellationToken)
                    .ConfigureAwait(false)
                ?? throw Invalid("The private instance proof has not been initialized.");

            Read(row);
        }

        if ((incarnation is null && !(instance && store.Binding.Descriptor.FixedInstanceKey is not null))
            || (requireVersion && version is null))
        {
            throw Invalid("The selected version owner has no complete initialized proof components.");
        }

        return (version, incarnation);

        void Read(
            GraphRelationalMutationRow row
        )
        {
            if (row.Source.Metadata.FindProperty("PrivateVersion") is { } property)
            {
                if (version is not null)
                {
                    throw Invalid("The version component has multiple mapped and private authorities.");
                }

                version = Proof(row, property);
            }

            if (row.Source.Metadata.FindProperty("PrivateIncarnation") is { } stamp)
            {
                if (incarnation is not null)
                {
                    throw Invalid("The incarnation component has multiple mapped and private authorities.");
                }

                incarnation = Proof(row, stamp);
            }
        }
    }

    private static GraphVersionProof? Mapped(
        GraphRelationalMutationRow? row,
        GraphRoleKind kind
    )
    {
        var selected = row?.Source.Roles.SingleOrDefault(role => role.Kind == kind);

        return selected is null || row is null
            ? null
            : Proof(
                row,
                selected.Properties.Single()
                    .Metadata);
    }

    private static GraphVersionProof Proof(
        GraphRelationalMutationRow row,
        IProperty property
    ) => new(
        row.Source.Metadata.Name,
        property.Name,
        Address(row),
        Provider(
            property.GetRelationalTypeMapping(),
            row.Value(property)));

    private static ReadOnlyCollection<GraphVersionField> Address(
        GraphRelationalMutationRow row
    )
    {
        var locator = row.Source.Metadata.FindPrimaryKey()
                ?.Properties
            ?? throw Invalid("An optimistic proof owner has no complete physical identity.");

        return Array.AsReadOnly(
            locator
                .Select(property => new GraphVersionField(
                    property.Name,
                    Provider(property.GetRelationalTypeMapping(), row.Value(property))))

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray());
    }

    private static async ValueTask<GraphVersionIdentity> IdentityAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow row,
        CancellationToken cancellationToken
    )
    {
        var key = row.Source.Key ?? throw Invalid("A canonical proof identity has no configured key shape.");
        var value = await store
            .ReadKeyAsync(row, key, cancellationToken)
            .ConfigureAwait(false);

        return new GraphVersionIdentity(row.Source.Path, CaptureCoordinates(store, key, value));
    }

    private static GraphVersionField[] CaptureCoordinates(
        GraphRelationalMutationStore store,
        GraphKeyDescriptor key,
        GraphKeyValue value
    )
    {
        var values = value.Split(key);
        var fields = new GraphVersionField[key.Components.Count];
        var mappings = store.Binding.Context.GetService<IRelationalTypeMappingSource>();

        for (var index = 0; index < fields.Length; index++)
        {
            var component = key.Components[index];
            var mapping = component.Property?.Metadata.GetRelationalTypeMapping()
                ?? GraphRelationalProjection.NativeMapping(component, mappings);

            fields[index] = new GraphVersionField(
                GraphMutationVersionIdentity.CoordinateName(component, index),
                Provider(mapping, values[index]));
        }

        return fields;
    }

    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    private static object? Provider(
        RelationalTypeMapping mapping,
        object? value
    ) => GraphScalarValueCodec.Clone(
        mapping.Converter is { } converter
            ? converter.ConvertToProvider(value)
            : value);
}
