namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Shares current proof owners and native private-address construction with every writer.</summary>
internal static partial class MySqlGraphVersions
{
    internal static IReadOnlyList<GraphPrivateProofSchema.Binding> PrivateStorage(
        GraphModelDescriptor definition
    )
    {
        List<GraphPrivateProofSchema.Binding> result = [];

        // WHY: PrivateStorage appends definition.Sources entries directly in their existing traversal order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < definition.Sources.Count; index++)
        {
            if (definition.Sources[index].PrivateProofs is not null)
            {
                result.Add(GraphPrivateProofSchema.Bind(definition, definition.Sources[index]));
            }
        }

        if (definition.PrivateInstanceProofs is not null)
        {
            result.Add(GraphPrivateProofSchema.Bind(definition, null));
        }

        return result;
    }

    internal static async Task RefreshPrivateAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphWriteProtection.ProtectedRow row,
        bool inserted,
        CancellationToken cancellationToken
    )
    {
        if (!inserted
            && protection.MappedVersionBefore is { } before
            && ReferenceEquals(before.Source, row.Source))
        {
            await VerifyMappedSourceAsync(protection, before, row, cancellationToken)
                .ConfigureAwait(false);
        }

        if (row.Source.PrivateProofs is not null)
        {
            await UsePrivateAsync(
                    protection,
                    row,
                    async (binding, table, point, existing, operationCancellationToken) =>
                    {
                        if ((inserted && existing is not null)
                            || (!inserted && existing is null))
                        {
                            throw Invalid(
                                "The original's actual private proof initialization does not match its lifecycle.");
                        }

                        await WritePrivateAsync(
                                protection,
                                binding,
                                table,
                                point,
                                existing,
                                initialize: inserted,
                                operationCancellationToken)
                            .ConfigureAwait(false);
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }

        await AdvanceInstanceAsync(protection, row.Source, cancellationToken)
            .ConfigureAwait(false);

        await VerifyMappedInstanceAsync(protection, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Keeps the genuine private owner alive while an actual data write can withdraw participation.</summary>
    internal static async ValueTask<MySqlGraphWriteProtection.ProtectedRow?> WithPrivateChangeAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphWriteProtection.ProtectedRow before,
        [InstantHandle(RequireAwait = true)]
        Func<CancellationToken, ValueTask<MySqlGraphWriteProtection.ProtectedRow?>> writeAndRead,
        CancellationToken cancellationToken
    )
    {
        using var predecessor = await PreparePrivateChangeAsync(protection, before, cancellationToken)
            .ConfigureAwait(false);

        var after = await writeAndRead(cancellationToken)
            .ConfigureAwait(false);

        await predecessor
            .ApplyAsync(after, cancellationToken)
            .ConfigureAwait(false);

        await AdvanceInstanceAsync(protection, before.Source, cancellationToken)
            .ConfigureAwait(false);

        await VerifyMappedInstanceAsync(protection, cancellationToken)
            .ConfigureAwait(false);

        return after;
    }

    internal static async Task RetirePrivateAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphWriteProtection.ProtectedRow row,
        CancellationToken cancellationToken
    )
    {
        if (row.Source.PrivateProofs is not null)
        {
            await UsePrivateAsync(
                    protection,
                    row,

                    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF
                    // Core and ADO.NET exchange them as object.
                    async (binding, table, _, existing, operationCancellationToken) =>
                    {
                        if (existing is null)
                        {
                            throw Invalid("An existing original cannot retire an uninitialized private proof.");
                        }

                        var actual = new MySqlGraphPhysicalSource.PointGroup(
                            binding
                                .Address
                                .Select(property => (object?)existing.ReadProviderOperand(0, property))
                                .ToArray());

                        await DeletePrivateAsync(protection, binding, table, actual, operationCancellationToken)
                            .ConfigureAwait(false);
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }

        await AdvanceInstanceAsync(protection, row.Source, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Initializes the private proofs of an owner that a Host save inserted.</summary>
    /// <remarks>
    /// An instance without its own initialized proof is still being introduced; InitializePrivateProofsAsync
    /// initializes all of its owners later, and Graph writes reject the instance until then.
    /// </remarks>
    internal static async Task InitializeHostOwnerAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphWriteProtection.ProtectedRow owner,
        CancellationToken cancellationToken
    )
    {
        if (protection.Descriptor.PrivateInstanceProofs is null
            || await HasPrivateAsync(protection, null, cancellationToken)
                .ConfigureAwait(false))
        {
            await RefreshPrivateAsync(protection, owner, inserted: true, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Retires the private proof of an owner that a Host save deletes, if the owner has one.</summary>
    /// <remarks>
    /// A lifecycle operation retires the proofs of its owners before its Host callback, and an instance that is still
    /// being introduced has none, so an owner without a proof leaves nothing to retire.
    /// </remarks>
    internal static async Task RetireHostOwnerAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphWriteProtection.ProtectedRow owner,
        CancellationToken cancellationToken
    )
    {
        if (await HasPrivateAsync(protection, owner, cancellationToken)
            .ConfigureAwait(false))
        {
            await RetirePrivateAsync(protection, owner, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private static async Task<bool> HasPrivateAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphWriteProtection.ProtectedRow? owner,
        CancellationToken cancellationToken
    )
    {
        var present = false;
        await UsePrivateAsync(
                protection,
                owner,
                (_, _, _, existing, _) =>
                {
                    present = existing is not null;

                    return Task.CompletedTask;
                },
                cancellationToken)
            .ConfigureAwait(false);

        return present;
    }

    internal static async Task RetireInstancePrivateAsync(
        MySqlGraphWriteProtection protection,
        CancellationToken cancellationToken
    )
    {
        if (protection.Descriptor.PrivateInstanceProofs is null)
        {
            return;
        }

        await UsePrivateAsync(
                protection,
                null,

                // WHY: Ending an instance requires its initialized private owner.
                // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
                async (binding, table, point, existing, operationCancellationToken) =>
                {
                    if (existing is null)
                    {
                        throw Invalid("The ending instance has no initialized private owner.");
                    }

                    await DeletePrivateAsync(protection, binding, table, point, operationCancellationToken)
                        .ConfigureAwait(false);
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task AdvanceInstanceAsync(
        MySqlGraphWriteProtection protection,
        GraphSourceDescriptor? alreadyAdvanced,
        CancellationToken cancellationToken
    )
    {
        if (protection.PrivateInstanceBefore is { Source.PrivateProofs.Version: true } owner
            && !ReferenceEquals(owner.Source, alreadyAdvanced))
        {
            await UsePrivateAsync(
                    protection,
                    owner,
                    (binding, table, point, existing, operationCancellationToken) => WritePrivateAsync(
                        protection,
                        binding,
                        table,
                        point,
                        existing
                        ?? throw Invalid("The actual instance source has no initialized private version owner."),
                        initialize: false,
                        operationCancellationToken),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (protection.Descriptor.PrivateInstanceProofs is not null)
        {
            await UsePrivateAsync(
                    protection,
                    null,
                    (binding, table, point, existing, operationCancellationToken) => WritePrivateAsync(
                        protection,
                        binding,
                        table,
                        point,
                        existing ?? throw Invalid("Initialize the existing instance proofs before ordinary writes."),
                        initialize: false,
                        operationCancellationToken),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
