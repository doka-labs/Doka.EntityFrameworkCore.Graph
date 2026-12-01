namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphVersions
{
    internal static async Task RequireAsync<TGraphKey>(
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

    private static async Task RequireInitializedAsync(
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

                    return Task.CompletedTask;
                },
                operationCancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task RequireOneAsync<TGraphKey>(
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

    private static void RequireSameAddress(
        GraphVersionState expected,
        GraphVersionState actual
    )
    {
        if (expected.Role != actual.Role
            || !expected.Domain.Equals(actual.Domain)
            || expected.Source != actual.Source
            || expected.Graph.Count != actual.Graph.Count)
        {
            throw Conflict("The supplied version belongs to another complete logical address.");
        }
    }

    private static GraphMutationRejectedException Conflict(
        string message
    ) => new(GraphMutationRejectionReason.VersionConflict, message);
}
