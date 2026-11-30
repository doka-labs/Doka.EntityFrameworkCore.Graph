namespace Doka.EntityFrameworkCore.Graph.MySql;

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

    internal static async ValueTask RefreshPrivateAsync(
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

    internal static async ValueTask RetirePrivateAsync(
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

    internal static async ValueTask RetireInstancePrivateAsync(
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

    private static async ValueTask AdvanceInstanceAsync(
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
                    (binding, table, point, existing, operationCancellationToken) =>
                        WritePrivateAsync(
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
                    (binding, table, point, existing, operationCancellationToken) =>
                        WritePrivateAsync(
                            protection,
                            binding,
                            table,
                            point,
                            existing
                            ?? throw Invalid("Initialize the existing instance proofs before ordinary writes."),
                            initialize: false,
                            operationCancellationToken),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Executes only while actual ordinary owner pages and native private operands remain alive.</summary>
    private static async ValueTask UsePrivateAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphWriteProtection.ProtectedRow? owner,
        Func<GraphPrivateProofSchema.Binding, MySqlGraphMutationTable, MySqlGraphPhysicalSource.PointGroup,
            MySqlGraphPhysicalSource.Page?, CancellationToken, ValueTask> action,
        CancellationToken cancellationToken
    )
    {
        using var scope = protection.BorrowVersionScope();
        var binding = GraphPrivateProofSchema.Bind(protection.Descriptor, owner?.Source);
        using var stored = scope.OpenProofSource(binding);
        var table = new MySqlGraphMutationTable(
            binding.Source.Metadata,
            protection.Binding.Context.GetService<ISqlGenerationHelper>());

        if (owner is null)
        {
            var point = new MySqlGraphPhysicalSource.PointGroup(
                binding
                    .Address
                    .Select(property => (object?)stored.PrefixPoint(property))
                    .ToArray());

            using var current = await stored
                .ReadGroupsAsync([point], cancellationToken)
                .ConfigureAwait(false);

            RequireSingle(current);
            await action(binding, table, point, current, cancellationToken)
                .ConfigureAwait(false);

            return;
        }

        using var domains = await MySqlGraphPrivateProofDomains
            .OpenAsync(
                scope,
                binding,
                stored.Columns,
                cancellationToken)
            .ConfigureAwait(false);

        using var features = new MySqlGraphFeatureSource(scope);
        var populations = new MySqlGraphObservedRelations(scope);
        await using var populationsDisposal = populations.ConfigureAwait(false);

        var row = Expression.Parameter(owner.Source.Metadata.ClrType, "versionOwner");
        Expression match = Expression.Constant(true);
        var locator = owner.Source.Metadata.FindPrimaryKey()
                ?.Properties
            ?? throw Invalid("An optimistic proof requires the actual owner's complete physical locator.");

        // WHY: Bind private owner locator equalities in actual primary-key order before composing the scoped query.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var propertyIndex = 0; propertyIndex < locator.Count; propertyIndex++)
        {
            var property = locator[propertyIndex];

            match = Expression.AndAlso(
                match,
                MySqlGraphProjection.Equal(
                    MySqlGraphProjection.Property(row, property),
                    Expression.Constant(
                        owner.Value(property),
                        property.ClrType)));
        }

        using var source = scope.OpenFeatureSource(
            owner.Source,
            MySqlGraphWriteProtection.MaintenanceScope.RequiredProperties(owner.Source),
            Expression.Lambda(match, row));

        using var page = await source
            .ReadAsync(2, cancellationToken)
            .ConfigureAwait(false);

        if (page is null
            || page.Count != 1)
        {
            throw Invalid("The actual private owner no longer has exactly one protected source row.");
        }

        await UsePrivateOwnerPageAsync(
                scope,
                features,
                stored,
                domains,
                populations,
                page,
                action,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static async ValueTask UsePrivateOwnerPageAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        MySqlGraphFeatureSource features,
        MySqlGraphWriteProtection.PrivateProofSource stored,
        MySqlGraphPrivateProofDomains domains,
        MySqlGraphObservedRelations populations,
        MySqlGraphWriteProtection.CurrentPage page,
        Func<GraphPrivateProofSchema.Binding, MySqlGraphMutationTable, MySqlGraphPhysicalSource.PointGroup,
            MySqlGraphPhysicalSource.Page?, CancellationToken, ValueTask> action,
        CancellationToken cancellationToken
    )
    {
        var protection = scope.Protection;
        var binding = stored.Binding;
        var source = page.Source;
        var table = new MySqlGraphMutationTable(
            binding.Source.Metadata,
            protection.Binding.Context.GetService<ISqlGenerationHelper>());

        if (source.Kind is GraphSourceKind.Edge)
        {
            foreach (var endpoint in new[] { source.SourceKey!, source.TargetKey! })
            {
                if (endpoint.PrincipalSourcePath is not null)
                {
                    await populations
                        .GetAsync(scope.CanonicalPrincipal(source, endpoint), cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }

        MySqlGraphObservedRelation Principal(
            GraphSourceDescriptor owner,
            GraphKeyDescriptor key
        ) => populations.Require(scope.CanonicalPrincipal(owner, key));

        var projection = MySqlGraphPrivateProofAddressAgreement.CreateObserved(
            protection.Descriptor,
            source,
            binding,
            protection.GraphKey,
            Principal);

        await page
            .EnsureNativeRelationAsync(cancellationToken)
            .ConfigureAwait(false);

        using var inputs = MySqlGraphObservedRelation.ObservedQueryInputs.FromOwner(
            protection.Frame,
            protection.Binding,
            page.NativeRelation,
            source.Kind is GraphSourceKind.Edge
                ? new[] { source.SourceKey!, source.TargetKey! }
                    .Where(endpoint => endpoint.PrincipalSourcePath is not null)
                    .Select(endpoint => Principal(source, endpoint))
                    .ToArray()
                : []);

        using var values = await features
            .ProjectObservedScalarsAsync(
                page,
                projection.Row,
                projection.Reads,
                inputs,
                cancellationToken)
            .ConfigureAwait(false);

        await populations
            .ObserveAllAsync(cancellationToken)
            .ConfigureAwait(false);

        for (var ordinal = 0; ordinal < page.Count; ordinal++)
        {
            var actual = values[ordinal];
            var kind = projection.Kind is { } kindIndex
                ? (EdgeKind?)actual[kindIndex]
                : null;

            var forward = actual[projection.Forward] is true;
            var reverse = kind is EdgeKind.Undirected
                && projection.Reverse is { } reverseIndex
                && actual[reverseIndex] is true;

            if ((projection.Kind is not null && kind is null)
                || (!forward && !reverse))
            {
                throw Invalid("The actual private owner has no complete native address agreement.");
            }

            using var address = await MySqlGraphPrivateProofOwnerRead
                .OpenObservedAsync(
                    scope,
                    features,
                    stored,
                    domains,
                    page,
                    ordinal,
                    forward,
                    reverse,
                    Principal,
                    cancellationToken)
                .ConfigureAwait(false);

            using var existing = await stored
                .ReadGroupsAsync([address.Group], cancellationToken)
                .ConfigureAwait(false);

            RequireSingle(existing);
            await action(binding, table, address.Group, existing, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private static void RequireSingle(
        MySqlGraphPhysicalSource.Page? current
    )
    {
        if (current is { Count: > 1 })
        {
            throw Invalid("An optimistic owner resolves to multiple current private proof rows.");
        }
    }

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    private static List<MySqlGraphParameter> PointParameters(
        GraphPrivateProofSchema.Binding binding,
        IReadOnlyList<object?> point
    )
    {
        var parameters = new List<MySqlGraphParameter>(point.Count);
        for (var index = 0; index < point.Count; index++)
        {
            var property = binding.Address[index];
            var name = "proofAddress" + index.ToString(CultureInfo.InvariantCulture);
            parameters.Add(
                point[index] switch
                {
                    MySqlGraphPhysicalSource.PrefixPointInput prefix => prefix.Parameter(property, name),
                    MySqlGraphPhysicalSource.ProviderOperand operand => operand.Parameter(property, name),
                    var literal => new MySqlGraphParameter(name, property.GetRelationalTypeMapping(), literal, false),
                });
        }

        return parameters;
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static async ValueTask WritePrivateAsync(
        MySqlGraphWriteProtection protection,
        GraphPrivateProofSchema.Binding binding,
        MySqlGraphMutationTable table,
        MySqlGraphPhysicalSource.PointGroup point,
        MySqlGraphPhysicalSource.Page? existing,
        bool initialize,
        CancellationToken cancellationToken
    )
    {
        var selected = existing is null
            ? point.Forward
            : binding
                .Address
                .Select(property => (object?)existing.ReadProviderOperand(0, property))
                .ToArray();

        var parameters = PointParameters(binding, selected);
        var stamps = new Dictionary<IProperty, Guid>();
        List<string> values = [];
        List<string> columns = [];
        for (var index = 0; index < binding.Components.Count; index++)
        {
            var property = binding.Components[index];
            if (!initialize
                && property.Name != "PrivateVersion")
            {
                continue;
            }

            var name = "proofStamp" + index.ToString(CultureInfo.InvariantCulture);
            var stamp = Guid.NewGuid();
            stamps.Add(property, stamp);
            parameters.Add(new MySqlGraphParameter(name, property.GetRelationalTypeMapping(), stamp, false));
            columns.Add(table.Column(property));
            values.Add($$"""@{{name}}""");
        }

        if (!initialize
            && values.Count == 0)
        {
            return;
        }

        var predicates = binding.Address.Select((property, index) => $$"""
            {{table.Column(property)}} = @proofAddress{{
                index.ToString(CultureInfo.InvariantCulture)
            }}
            """);

        var sql = initialize
            ? $$"""
            INSERT INTO {{table.Address}} ({{
                string.Join(", ", binding.Address.Select(property => table.Column(property)))
            }}, {{string.Join(", ", columns)}}) VALUES ({{
                string.Join(
                    ", ",
                    parameters
                        .Take(binding.Address.Count)
                        .Select(parameter => $$"""@{{parameter.Name}}"""))
            }},
             {{string.Join(", ", values)}})
            """
            : $$"""
            UPDATE {{table.Address}} SET {{
                string.Join(
                    ", ",
                    columns.Zip(
                        values,
                        (column, value) => $$"""{{column}} = {{value}}"""))
            }} WHERE {{string.Join(" AND ", predicates)}}
            """;

        protection.BeforePrivateProofEffect();
        var affected = await MySqlGraphCommand
            .ExecuteAsync(
                protection.Frame.Lease,
                protection.Frame.Execution,
                sql,
                parameters,
                cancellationToken)
            .ConfigureAwait(false);

        if (affected != 1)
        {
            throw Invalid("The actual private proof write did not affect exactly one owner.");
        }

        using var scope = protection.BorrowVersionScope();
        using var stored = scope.OpenProofSource(binding);
        using var observed = await stored
            .ReadGroupsAsync(
                [new MySqlGraphPhysicalSource.PointGroup(selected)],
                cancellationToken)
            .ConfigureAwait(false);

        if (observed is not { Count: 1 })
        {
            throw Invalid("The actual written private proof did not produce one current native owner.");
        }

        foreach (var (property, stamp) in stamps)
        {
            if (observed.Value(0, property) is not Guid actual
                || actual != stamp)
            {
                throw Invalid("The actual private proof readback does not contain the supplied opaque stamp.");
            }
        }
    }

    private static async ValueTask DeletePrivateAsync(
        MySqlGraphWriteProtection protection,
        GraphPrivateProofSchema.Binding binding,
        MySqlGraphMutationTable table,
        MySqlGraphPhysicalSource.PointGroup point,
        CancellationToken cancellationToken
    )
    {
        var parameters = PointParameters(binding, point.Forward);
        var match = string.Join(
            " AND ",
            binding.Address.Select((property, index) => $$"""
                {{table.Column(property)}} = @proofAddress{{
                    index.ToString(CultureInfo.InvariantCulture)
                }}
                """));

        protection.BeforePrivateProofEffect();
        var affected = await MySqlGraphCommand
            .ExecuteAsync(
                protection.Frame.Lease,
                protection.Frame.Execution,
                $$"""DELETE FROM {{table.Address}} WHERE {{match}}""",
                parameters,
                cancellationToken)
            .ConfigureAwait(false);

        if (affected != 1)
        {
            throw Invalid("The actual private proof retirement did not remove exactly one owner.");
        }

        using var scope = protection.BorrowVersionScope();
        using var stored = scope.OpenProofSource(binding);
        using var observed = await stored
            .ReadGroupsAsync([point], cancellationToken)
            .ConfigureAwait(false);

        if (observed is not null)
        {
            throw Invalid("The retired private proof remains present under its protected native address.");
        }
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
