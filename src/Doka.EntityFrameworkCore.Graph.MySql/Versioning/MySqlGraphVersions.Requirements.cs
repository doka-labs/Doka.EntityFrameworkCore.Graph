namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphVersions
{
    private static async Task RequireProofAsync(
        MySqlGraphMutationScope scope,
        GraphBinding binding,
        GraphVersionProof supplied,
        GraphVersionProof current,
        CancellationToken cancellationToken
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
                cancellationToken)
            .ConfigureAwait(false);

        await RequireScalarAsync(
                scope,
                binding,
                property,
                supplied.Value,
                current.Value,
                cancellationToken,
                raw: true)
            .ConfigureAwait(false);
    }

    private static async Task RequireMatchAsync(
        MySqlGraphMutationScope scope,
        GraphBinding binding,
        GraphVersionState expected,
        GraphVersionState actual,
        CancellationToken cancellationToken
    )
    {
        RequireSameAddress(expected, actual);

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

        await RequireProofAsync(scope, binding, expected.Version, actual.Version, cancellationToken)
            .ConfigureAwait(false);

        await RequireProofAsync(scope, binding, expected.Incarnation, actual.Incarnation, cancellationToken)
            .ConfigureAwait(false);

        if (expected.InstanceIncarnation is { } instance
            && actual.InstanceIncarnation is { } currentInstance)
        {
            await RequireProofAsync(scope, binding, instance, currentInstance, cancellationToken)
                .ConfigureAwait(false);
        }
        else if (expected.InstanceIncarnation is not null
            || actual.InstanceIncarnation is not null)
        {
            throw Conflict("The supplied token omitted or changed its authoritative instance lifetime proof.");
        }
    }

    private static async Task RequireFieldsAsync(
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
    private static async Task RequireScalarAsync(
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
    private static async Task RequireProviderScalarAsync(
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
}
