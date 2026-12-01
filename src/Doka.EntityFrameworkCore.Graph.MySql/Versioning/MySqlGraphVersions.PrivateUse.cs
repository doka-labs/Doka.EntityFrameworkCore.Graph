namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphVersions
{
    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Executes only while actual ordinary owner pages and native private operands remain alive.</summary>
    private static async Task UsePrivateAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphWriteProtection.ProtectedRow? owner,
        Func<GraphPrivateProofSchema.Binding, MySqlGraphMutationTable, MySqlGraphPhysicalSource.PointGroup,
            MySqlGraphPhysicalSource.Page?, CancellationToken, Task> action,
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

    private static async Task UsePrivateOwnerPageAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        MySqlGraphFeatureSource features,
        MySqlGraphWriteProtection.PrivateProofSource stored,
        MySqlGraphPrivateProofDomains domains,
        MySqlGraphObservedRelations populations,
        MySqlGraphWriteProtection.CurrentPage page,
        Func<GraphPrivateProofSchema.Binding, MySqlGraphMutationTable, MySqlGraphPhysicalSource.PointGroup,
            MySqlGraphPhysicalSource.Page?, CancellationToken, Task> action,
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
            var (forward, reverse) = Agreement(projection, values[ordinal]);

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

    // WHY: Agreement cells carry the CLR types of their projected expressions; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Reads the owner's forward and reverse address agreement; at least one must hold.</summary>
    private static (bool Forward, bool Reverse) Agreement(
        MySqlGraphPrivateProofAddressAgreement.Projection projection,
        object?[] actual
    )
    {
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

        return (forward, reverse);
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
}
