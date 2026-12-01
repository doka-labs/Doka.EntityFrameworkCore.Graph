namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class MySqlGraphVersions
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    internal static async ValueTask<GraphVersionState> CaptureAsync(
        MySqlGraphWriteProtection protection,
        GraphVersionRole role,
        MySqlGraphWriteProtection.ProtectedRow? row,
        CancellationToken cancellationToken
    )
    {
        if (row is null
            && (role is not GraphVersionRole.Instance
                || protection.Descriptor.PrivateInstanceProofs is null))
        {
            throw Invalid("The addressed version owner is absent or has no declared instance proof.");
        }

        GraphVersionProof? privateVersion = null;
        GraphVersionProof? privateIncarnation = null;
        if (row?.Source.PrivateProofs is not null)
        {
            await ReadPrivateAsync(row, operationCancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }

        if (role is GraphVersionRole.Instance
            && protection.Descriptor.PrivateInstanceProofs is not null)
        {
            await ReadPrivateAsync(null, operationCancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }

        async ValueTask ReadPrivateAsync(
            MySqlGraphWriteProtection.ProtectedRow? privateRow,
            CancellationToken operationCancellationToken
        ) => await UsePrivateAsync(
                protection,
                privateRow,
                (binding, _, _, current, callbackCancellationToken) =>
                {
                    protection.Frame.Execution.Checkpoint(callbackCancellationToken);

                    if (current is null)
                    {
                        throw Invalid(
                            "Initialize the existing state's complete private proofs before reading a version.");
                    }

                    // WHY: CaptureAsync checks binding.Components in stored order and stops at the first invalid
                    // coordinate.
                    // ReSharper disable once ForCanBeConvertedToForeach
                    for (var index = 0; index < binding.Components.Count; index++)
                    {
                        var property = binding.Components[index];
                        if (current.IsNull(0, property, protection.Frame))
                        {
                            throw Invalid("An initialized private proof component cannot be NULL.");
                        }

                        var proof = PrivateProof(binding, current, property);
                        if (property.Name == "PrivateVersion")
                        {
                            if (privateVersion is not null)
                            {
                                throw Invalid("The version component has more than one selected private owner.");
                            }

                            privateVersion = proof;
                        }
                        else if (property.Name == "PrivateIncarnation")
                        {
                            if (privateIncarnation is not null)
                            {
                                throw Invalid("The incarnation component has more than one selected private owner.");
                            }

                            privateIncarnation = proof;
                        }
                    }

                    return Task.CompletedTask;
                },
                operationCancellationToken)
            .ConfigureAwait(false);

        var (version, incarnation) = VersionComponents(row, privateVersion, privateIncarnation);
        var graph = GraphFields(protection);

        var address = row is null
            ? []
            : Address(row);

        var instanceIncarnation = role is GraphVersionRole.Instance
            ? null
            : await CaptureInstanceIncarnationAsync(protection, cancellationToken)
                .ConfigureAwait(false);

        var logical = await CaptureLogicalIdentityAsync(protection, role, row, cancellationToken)
            .ConfigureAwait(false);

        return new GraphVersionState(
            role,
            protection.Binding.ReferenceDomain,
            graph,
            row?.Source.Path ?? "$instance",
            address,
            version,
            incarnation,
            instanceIncarnation,
            logical.Identities,
            logical.Kind);
    }

    private static (GraphVersionProof Version, GraphVersionProof Incarnation) VersionComponents(
        MySqlGraphWriteProtection.ProtectedRow? row,
        GraphVersionProof? privateVersion,
        GraphVersionProof? privateIncarnation
    )
    {
        var mappedVersion = Mapped(row, GraphRoleKind.Version);
        var mappedIncarnation = Mapped(row, GraphRoleKind.Incarnation);
        if ((mappedVersion is not null && privateVersion is not null)
            || (mappedIncarnation is not null && privateIncarnation is not null))
        {
            throw Invalid("An optimistic component has ambiguous mapped and private ownership.");
        }

        var version = mappedVersion
            ?? privateVersion
            ?? throw Invalid("The addressed owner has no complete declared version component.");

        var incarnation = mappedIncarnation
            ?? privateIncarnation
            ?? throw Invalid("The addressed owner has no complete declared incarnation component.");

        return (version, incarnation);
    }

    /// <summary>Captures the provider values of the operation's graph coordinates.</summary>
    private static GraphVersionField[] GraphFields(
        MySqlGraphWriteProtection protection
    )
    {
        var graphSource = protection.Descriptor.Sources.FirstOrDefault(source => source.GraphKey is not null);

        if (graphSource?.GraphKey is not { } graphKey)
        {
            return [];
        }

        var graphParts = protection.GraphKey.Split(graphKey);
        var fields = new GraphVersionField[graphKey.Components.Count];

        for (var index = 0; index < fields.Length; index++)
        {
            var component = graphKey.Components[index];
            fields[index] = new GraphVersionField(
                CoordinateName(component, index),
                component.Property is { } mapped
                    ? Provider(mapped.Metadata, graphParts[index])
                    : Provider(
                        MySqlGraphProjection.NativeMapping(
                            component,
                            protection.Binding.Context.GetService<IRelationalTypeMappingSource>()),
                        graphParts[index]));
        }

        return fields;
    }

    private static GraphVersionProof PrivateProof(
        GraphPrivateProofSchema.Binding binding,
        MySqlGraphPhysicalSource.Page current,
        IProperty property
    ) => new(
        binding.Source.Metadata.Name,
        property.Name,
        Array.AsReadOnly(
            binding
                .Address
                .Select(address => new GraphVersionField(
                    address.Name,
                    GraphScalarValueCodec.Clone(
                        current.ProviderValue(0, address)
                            .Value)))

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray()),
        GraphScalarValueCodec.Clone(
            current.ProviderValue(0, property)
                .Value));

    private static async ValueTask<GraphVersionProof?> CaptureInstanceIncarnationAsync(
        MySqlGraphWriteProtection protection,
        CancellationToken cancellationToken
    )
    {
        var owner = await protection
            .VersionInstanceAsync(cancellationToken)
            .ConfigureAwait(false);

        var result = Mapped(owner, GraphRoleKind.Incarnation);
        if (owner?.Source.PrivateProofs?.Incarnation is true)
        {
            await ReadPrivateAsync(owner, operationCancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }

        if (protection.Descriptor.PrivateInstanceProofs?.Incarnation is true)
        {
            await ReadPrivateAsync(null, operationCancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }

        if (result is null
            && protection.Descriptor.FixedInstanceKey is null)
        {
            throw Invalid("A dynamic graph token requires its authoritative instance incarnation proof.");
        }

        return result;

        async ValueTask ReadPrivateAsync(
            MySqlGraphWriteProtection.ProtectedRow? actual,
            CancellationToken operationCancellationToken
        ) => await UsePrivateAsync(
                protection,
                actual,
                (binding, _, _, current, callbackCancellationToken) =>
                {
                    protection.Frame.Execution.Checkpoint(callbackCancellationToken);

                    if (current is null
                        || result is not null)
                    {
                        throw Invalid("The authoritative instance incarnation is missing or multiply owned.");
                    }

                    var property = binding.Components.Single(component => component.Name == "PrivateIncarnation");
                    if (current.IsNull(0, property, protection.Frame))
                    {
                        throw Invalid("The authoritative instance incarnation is uninitialized.");
                    }

                    result = PrivateProof(binding, current, property);

                    return Task.CompletedTask;
                },
                operationCancellationToken)
            .ConfigureAwait(false);
    }

    private static GraphVersionProof? Mapped(
        MySqlGraphWriteProtection.ProtectedRow? row,
        GraphRoleKind kind
    )
    {
        if (row is null)
        {
            return null;
        }

        var roles = row
            .Source
            .Roles
            .Where(role => role.Kind == kind)
            .ToArray();

        if (roles.Length == 0)
        {
            return null;
        }

        if (roles.Length != 1
            || roles[0].Properties.Count != 1)
        {
            throw Invalid("The selected optimistic proof component has ambiguous mapped ownership.");
        }

        var property = roles[0]
            .Properties[0].Metadata;

        return new GraphVersionProof(
            row.Source.Metadata.Name,
            property.Name,
            Address(row),
            GraphScalarValueCodec.Clone(row.NativeValue(property)));
    }
}
