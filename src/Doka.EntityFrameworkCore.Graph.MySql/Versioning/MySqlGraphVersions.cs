namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphVersions
{
    internal static async ValueTask RequireAsync<TGraphKey>(
        MySqlGraphMutationScope scope,
        MySqlGraphWriteProtection protection,
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionRole role,
        GraphKeyValue? logicalKey,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
    {
        await CaptureMappedBeforeAsync(protection, role, logicalKey, cancellationToken)
            .ConfigureAwait(false);

        await RequireInitializedAsync(protection, role, logicalKey, cancellationToken)
            .ConfigureAwait(false);

        // WHY: RequireAsync walks binding.VersionPreconditions in stored order, completing each native operation
        // before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < binding.VersionPreconditions.Count; index++)
        {
            await RequireOneAsync(
                    scope,
                    protection,
                    binding,
                    binding.VersionPreconditions[index],
                    role,
                    logicalKey,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private static async ValueTask RequireInitializedAsync(
        MySqlGraphWriteProtection protection,
        GraphVersionRole role,
        GraphKeyValue? key,
        CancellationToken cancellationToken
    )
    {
        if (protection.Descriptor.PrivateInstanceProofs is null
            && protection.Descriptor.Sources.All(source => source.PrivateProofs is null))
        {
            return;
        }

        if (protection.Descriptor.PrivateInstanceProofs is not null)
        {
            await RequirePrivateAsync(null, operationCancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }

        if (protection.Descriptor.Sources.Any(source => source.Kind is GraphSourceKind.Instance
            && source.PrivateProofs is not null))
        {
            protection.PrivateInstanceBefore ??= await protection
                .VersionInstanceAsync(cancellationToken)
                .ConfigureAwait(false);

            if (protection.PrivateInstanceBefore?.Source.PrivateProofs is not null)
            {
                await RequirePrivateAsync(
                        protection.PrivateInstanceBefore,
                        operationCancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        var row = role switch
        {
            GraphVersionRole.Edge => protection.Originals.Count == 1
                ? protection.Originals[0]
                : null,
            GraphVersionRole.Node when key is GraphSourceKey node => await protection
                .LifecycleNodeAsync(
                    node,
                    before: true,
                    cancellationToken)
                .ConfigureAwait(false),
            GraphVersionRole.Instance => await protection
                .VersionInstanceAsync(cancellationToken)
                .ConfigureAwait(false),
            _ => null,
        };

        if (row?.Source.PrivateProofs is not null)
        {
            await RequirePrivateAsync(row, operationCancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }

        async ValueTask RequirePrivateAsync(
            MySqlGraphWriteProtection.ProtectedRow? owner,
            CancellationToken operationCancellationToken
        ) => await UsePrivateAsync(
                protection,
                owner,
                (binding, _, _, current, callbackCancellationToken) =>
                {
                    protection.Frame.Execution.Checkpoint(callbackCancellationToken);

                    if (current is null)
                    {
                        throw Invalid("Initialize the complete existing private proof state before ordinary writes.");
                    }

                    // WHY: RequireInitializedAsync checks binding.Components in stored order and stops at the first
                    // invalid coordinate.
                    // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
                    for (var index = 0; index < binding.Components.Count; index++)
                    {
                        if (current.IsNull(0, binding.Components[index], protection.Frame))
                        {
                            throw Invalid("An existing private proof component is uninitialized.");
                        }
                    }

                    return ValueTask.CompletedTask;
                },
                operationCancellationToken)
            .ConfigureAwait(false);
    }

    private static async ValueTask RequireOneAsync<TGraphKey>(
        MySqlGraphMutationScope scope,
        MySqlGraphWriteProtection protection,
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionState expected,
        GraphVersionRole role,
        GraphKeyValue? logicalKey,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
    {
        var group = MySqlGraphMutationGroup.Find(binding.HostBinding);
        group?.RequireGraph(binding);
        if (expected.Role is GraphVersionRole.Instance
            && group?.IsVersionConsumed(expected) is true)
        {
            return;
        }

        if (expected.Role != role
            && expected.Role is not GraphVersionRole.Instance)
        {
            throw Conflict("The version precondition addresses another logical role.");
        }

        var targetRole = expected.Role;
        var row = targetRole switch
        {
            GraphVersionRole.Edge => protection.Originals.Count == 1
                ? protection.Originals[0]
                : null,
            GraphVersionRole.Node => await protection
                .LifecycleNodeAsync(
                    logicalKey as GraphSourceKey
                    ?? throw Invalid("The addressed node key is absent."),
                    before: true,
                    cancellationToken)
                .ConfigureAwait(false),
            GraphVersionRole.Instance => await protection
                .VersionInstanceAsync(cancellationToken)
                .ConfigureAwait(false),
            _ => throw Invalid("The version role is unknown."),
        };

        if (row is null
            && targetRole is not GraphVersionRole.Instance)
        {
            throw Conflict("The supplied version's addressed owner is no longer present.");
        }

        var actual = await CaptureAsync(protection, targetRole, row, cancellationToken)
            .ConfigureAwait(false);

        await RequireMatchAsync(scope, binding.HostBinding, expected, actual, cancellationToken)
            .ConfigureAwait(false);

        if (expected.Role is GraphVersionRole.Instance)
        {
            group?.MarkVersionConsumed(expected);
        }
    }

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

                    return ValueTask.CompletedTask;
                },
                operationCancellationToken)
            .ConfigureAwait(false);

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

        var graphSource = protection.Descriptor.Sources.FirstOrDefault(source => source.GraphKey is not null);
        var graphParts = graphSource?.GraphKey is { } shape
            ? protection.GraphKey.Split(shape)
            : [];

        var graph = graphSource?.GraphKey is { } graphKey
            ? graphKey
                .Components
                .Select((component, index) => new GraphVersionField(
                    CoordinateName(component, index),
                    component.Property is { } mapped
                        ? Provider(mapped.Metadata, graphParts[index])
                        : Provider(
                            MySqlGraphProjection.NativeMapping(
                                component,
                                protection.Binding.Context.GetService<IRelationalTypeMappingSource>()),
                            graphParts[index])))
                .ToArray()
            : [];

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

                    return ValueTask.CompletedTask;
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

    private static GraphVersionField[] Address(
        MySqlGraphWriteProtection.ProtectedRow row
    ) => MySqlGraphSourceQuery
        .Locator(row.Source)
        .Select(property => new GraphVersionField(
            property.Name,
            GraphScalarValueCodec.Clone(row.NativeValue(property))))

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    private static object? Provider(
        IProperty property,
        object? value
    ) => Provider(property.GetRelationalTypeMapping(), value);

    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    private static object? Provider(
        RelationalTypeMapping mapping,
        object? value
    )
    {
        return GraphScalarValueCodec.Clone(
            mapping.Converter is { } converter
                ? converter.ConvertToProvider(value)
                : value);
    }

    private static async ValueTask RequireMatchAsync(
        MySqlGraphMutationScope scope,
        GraphBinding binding,
        GraphVersionState expected,
        GraphVersionState actual,
        CancellationToken cancellationToken
    )
    {
        if (expected.Role != actual.Role
            || !expected.Domain.Equals(actual.Domain)
            || expected.Source != actual.Source
            || expected.Graph.Count != actual.Graph.Count)
        {
            throw Conflict("The supplied version belongs to another complete logical address.");
        }

        for (var index = 0; index < actual.Graph.Count; index++)
        {
            var field = actual.Graph[index];
            if (expected.Graph[index].Property != field.Property)
            {
                throw Conflict("The version instance address has a different declared projection.");
            }

            var shape = binding.Descriptor.Sources.First(source => source.GraphKey is not null)
                .GraphKey!;

            var component = shape.Components[index];
            if (component.Property is null)
            {
                var mapping = MySqlGraphProjection.NativeMapping(
                    component,
                    binding.Context.GetService<IRelationalTypeMappingSource>());

                await RequireProviderScalarAsync(
                        scope,
                        mapping,
                        component.NativeValue?.Collation,
                        expected.Graph[index].Value,
                        field.Value,
                        cancellationToken)
                    .ConfigureAwait(false);

                continue;
            }

            await RequireScalarAsync(
                    scope,
                    binding,
                    component.Property.Metadata,
                    expected.Graph[index].Value,
                    field.Value,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (actual.Source != "$instance")
        {
            var source = binding.Descriptor.Sources.Single(candidate => candidate.Path == actual.Source);
            await RequireFieldsAsync(
                    scope,
                    binding,
                    source.Metadata,
                    expected.Address,
                    actual.Address,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        else if (expected.Address.Count != 0)
        {
            throw Conflict("A global instance version cannot carry a source-row locator.");
        }

        await RequireLogicalIdentityAsync(scope, binding, expected, actual, cancellationToken)
            .ConfigureAwait(false);

        await RequireProofAsync(expected.Version, actual.Version, operationCancellationToken: cancellationToken)
            .ConfigureAwait(false);

        await RequireProofAsync(expected.Incarnation, actual.Incarnation, operationCancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (expected.InstanceIncarnation is { } instance
            && actual.InstanceIncarnation is { } currentInstance)
        {
            await RequireProofAsync(instance, currentInstance, operationCancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }
        else if (expected.InstanceIncarnation is not null
            || actual.InstanceIncarnation is not null)
        {
            throw Conflict("The supplied token omitted or changed its authoritative instance lifetime proof.");
        }

        async ValueTask RequireProofAsync(
            GraphVersionProof supplied,
            GraphVersionProof current,
            CancellationToken operationCancellationToken
        )
        {
            if (supplied.Entity != current.Entity
                || supplied.Property != current.Property)
            {
                throw Conflict("The version proof component belongs to another declared owner.");
            }

            var metadata = binding.Context.Model.FindEntityType(current.Entity)
                ?? throw Invalid("The actual proof metadata is absent.");

            var property = metadata.FindProperty(current.Property)
                ?? throw Invalid("The actual proof component is absent.");

            await RequireFieldsAsync(
                    scope,
                    binding,
                    metadata,
                    supplied.Address,
                    current.Address,
                    operationCancellationToken)
                .ConfigureAwait(false);

            await RequireScalarAsync(
                    scope,
                    binding,
                    property,
                    supplied.Value,
                    current.Value,
                    operationCancellationToken,
                    raw: true)
                .ConfigureAwait(false);
        }
    }

    private static async ValueTask RequireFieldsAsync(
        MySqlGraphMutationScope scope,
        GraphBinding binding,
        IEntityType metadata,
        IReadOnlyList<GraphVersionField> expected,
        IReadOnlyList<GraphVersionField> actual,
        CancellationToken cancellationToken
    )
    {
        if (expected.Count != actual.Count)
        {
            throw Conflict("The supplied proof has an incomplete native owner locator.");
        }

        for (var index = 0; index < actual.Count; index++)
        {
            if (expected[index].Property != actual[index].Property)
            {
                throw Conflict("The supplied proof has a different native owner locator.");
            }

            var property = metadata.FindProperty(actual[index].Property)
                ?? throw Invalid("The actual native owner locator is absent.");

            await RequireScalarAsync(
                    scope,
                    binding,
                    property,
                    expected[index].Value,
                    actual[index].Value,
                    cancellationToken,
                    raw: true)
                .ConfigureAwait(false);
        }
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static async ValueTask RequireScalarAsync(
        MySqlGraphMutationScope scope,
        GraphBinding binding,
        IProperty property,
        object? expected,
        object? actual,
        CancellationToken cancellationToken,
        bool raw = false
    )
    {
        var definition = binding.Descriptor;
        var entity = property.DeclaringType.Name;
        var native = (definition.PrivateInstanceProofs is not null
                && entity == GraphConstraintReconciler.ProofEntityName(definition.Identity, null))
            || definition.Sources.Any(source => source.PrivateProofs is not null
                && entity == GraphConstraintReconciler.ProofEntityName(definition.Identity, source.Path));

        var mapping = true switch
        {
            _ when raw && actual is not null => native switch
            {
                true => MySqlGraphPhysicalSource.ProviderMapping(property, actual.GetType()),
                _ => MySqlGraphNativeScalarMapping.Create(property, actual.GetType()),
            },
            _ => property.GetRelationalTypeMapping(),
        };

        var facts = binding.Descriptor.NativeFacts?.Properties.SingleOrDefault(fact =>
            fact.EntityName == property.DeclaringType.Name && fact.PropertyName == property.Name);

        await RequireProviderScalarAsync(scope, mapping, facts?.Collation, expected, actual, cancellationToken)
            .ConfigureAwait(false);
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static async ValueTask RequireProviderScalarAsync(
        MySqlGraphMutationScope scope,
        RelationalTypeMapping mapping,
        string? collation,
        object? expected,
        object? actual,
        CancellationToken cancellationToken
    )
    {
        var expectedType = mapping.Converter?.ProviderClrType ?? mapping.ClrType;
        if ((expected is not null && !expectedType.IsInstanceOfType(expected))
            || (actual is not null && !expectedType.IsInstanceOfType(actual)))
        {
            throw Conflict("The version scalar does not match its actual provider type.");
        }

        var left = mapping.Converter is { } converter
            ? converter.ConvertFromProvider(expected)
            : expected;

        var right = mapping.Converter is { } actualConverter
            ? actualConverter.ConvertFromProvider(actual)
            : actual;

        if (!await MySqlGraphNativeLiteralEquality
            .MatchMappedAsync(
                scope,
                mapping,
                collation,
                left,
                right,
                cancellationToken)
            .ConfigureAwait(false))
        {
            throw Conflict("The supplied optimistic proof is stale or belongs to another incarnation or address.");
        }
    }

    private static GraphMutationRejectedException Conflict(
        string message
    ) => new(GraphMutationRejectionReason.VersionConflict, message);
}
