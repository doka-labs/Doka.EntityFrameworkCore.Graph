namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Owns a bounded raw principal read tied to one genuine current owner-page occurrence.</summary>
internal sealed class MySqlGraphPrivateProofPrincipalRead : IDisposable
{
    private readonly MySqlGraphMutationScope _frame;
    private readonly int _ownerOrdinal;
    private readonly MySqlGraphWriteProtection.CurrentPage _ownerPage;
    private readonly IProperty _property;
    private readonly List<MySqlGraphObservedRelation> _relations = [];
    private readonly MySqlGraphWriteProtection.MaintenanceScope _scope;
    private bool _disposed;
    private long _retained = 1;
    private MySqlGraphObservedCursor? _staged;
    private MySqlGraphObservedRelation.ObservedQueryInputs? _stagedInputs;
    private MySqlGraphObservedCursor.Page? _stagedPage;

    private MySqlGraphPrivateProofPrincipalRead(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        MySqlGraphWriteProtection.CurrentPage ownerPage,
        int ownerOrdinal,
        IProperty property
    )
    {
        _scope = scope;
        _frame = scope.Protection.Frame;
        _ownerPage = ownerPage;
        _ownerOrdinal = ownerOrdinal;
        _property = property;
    }

    /// <summary>Reports zero, one or at least two actual participating physical principal rows.</summary>
    internal int Count
    {
        get
        {
            RequireCurrent();

            return _stagedPage?.Count ?? 0;
        }
    }

    /// <summary>Releases the principal page and source before the caller releases its borrowed owner page.</summary>
    public void Dispose() => GraphReadCleanup.Throw(Release(null));

    /// <summary>Gets the sole selected raw field without authorizing cross-property transport.</summary>
    internal MySqlGraphPhysicalSource.ProviderOperand Operand()
    {
        if (Count != 1)
        {
            throw Invalid("A raw principal operand requires exactly one current physical principal row.");
        }

        return _stagedPage!.ProviderOperand(0, _property);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Reads at most two indexed staged principals without exporting a canonical SourceRead root.</summary>
    internal static async ValueTask<MySqlGraphPrivateProofPrincipalRead> OpenObservedAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        MySqlGraphFeatureSource features,
        GraphPrivateProofSchema.Binding binding,
        MySqlGraphWriteProtection.CurrentPage ownerPage,
        int ownerOrdinal,
        int coordinate,
        int use,
        bool reversed,
        Func<GraphSourceDescriptor, GraphKeyDescriptor, MySqlGraphObservedRelation> observed,
        CancellationToken cancellationToken
    )
    {
        var protection = scope.Protection;
        var frame = protection.Frame;
        var selected = SelectPrincipal(
            scope,
            binding,
            ownerPage,
            ownerOrdinal,
            coordinate,
            use,
            reversed,
            cancellationToken);

        var actual = selected.Binding;
        var projection = selected.Projection;
        var key = selected.Key;
        var property = selected.Property;
        var read = Create(scope, ownerPage, ownerOrdinal, property);

        try
        {
            var population = Resolve(ownerPage.Source, key);
            var source = population.Layout.Source;
            await ownerPage
                .EnsureNativeRelationAsync(cancellationToken)
                .ConfigureAwait(false);

            var owners = features.PageQuery(ownerPage, ownerOrdinal);
            var owner = Expression.Parameter(owners.ElementType, "privateObservedOwner");
            var principal = Expression.Parameter(source.Metadata.ClrType, "privateObservedPrincipal");
            var carrier = Expression.Parameter(population.Query.ElementType, "privateObservedCarrier");
            var predicate = projection.Origin is GraphPrivateProofSchema.ForeignKeyOrigin original
                ? MySqlGraphOriginalIdentity.EqualEndpointObserved(
                    protection.Descriptor,
                    source,
                    source.Key!,
                    principal,
                    ownerPage.Source,
                    GraphPrivateProofSchema.Opposite(actual, original.Key),
                    owner,
                    Resolve)
                : GraphRelationalEndpointMembership.Match(key, source, owner, principal);

            var mapped = MySqlGraphSourceQuery.RemapObserved(population.Layout, principal, carrier, predicate);
            var staged = read.OpenStaged(population, owners, Expression.Lambda(mapped, owner), carrier);
            read._stagedPage = await staged
                .ReadAsync(2, cancellationToken)
                .ConfigureAwait(false);

            if (read._stagedPage is { NativePage.Capacity: < 2 })
            {
                throw frame.Execution.CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
            }

            ownerPage.RequireRow(scope, ownerPage[ownerOrdinal]);

            return read;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(read.Release(primary));

            throw;
        }

        MySqlGraphObservedRelation Resolve(
            GraphSourceDescriptor dependent,
            GraphKeyDescriptor endpoint
        )
        {
            var relation = observed(dependent, endpoint);
            relation.RequireCurrent(frame, protection.Descriptor);

            if (!ReferenceEquals(relation.Layout.DependentSource, dependent)
                || !ReferenceEquals(relation.Layout.Endpoint, endpoint))
            {
                throw Invalid("The raw principal selected another observed source or endpoint occurrence.");
            }

            if (!read._relations.Contains(relation))
            {
                frame.Execution.Retain(1);

                try
                {
                    read._relations.Add(relation);
                    read._retained++;
                }
                catch (Exception primary)
                {
                    GraphReadCleanup.Throw(
                        MySqlGraphMutationCleanup.Release(
                            frame.Boundary,
                            frame.Execution,
                            1,
                            primary));

                    throw;
                }
            }

            return relation;
        }
    }

    private static MySqlGraphPrivateProofPrincipalRead Create(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        MySqlGraphWriteProtection.CurrentPage ownerPage,
        int ownerOrdinal,
        IProperty property
    )
    {
        var frame = scope.Protection.Frame;
        frame.Execution.Retain(1);

        try
        {
            return new MySqlGraphPrivateProofPrincipalRead(scope, ownerPage, ownerOrdinal, property);
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(MySqlGraphMutationCleanup.Release(frame.Boundary, frame.Execution, 1, primary));

            throw;
        }
    }

    /// <summary>Opens the staged cursor over principals that participate with this owner row.</summary>
    private MySqlGraphObservedCursor OpenStaged(
        MySqlGraphObservedRelation population,
        IQueryable owners,
        LambdaExpression member,
        ParameterExpression carrier
    )
    {
        var participation = Expression.Lambda(MySqlGraphSourceQuery.Any(owners, member), carrier);
        _stagedInputs = MySqlGraphObservedRelation.ObservedQueryInputs.FromOwner(
            _frame,
            _scope.Protection.Binding,
            _ownerPage.NativeRelation,
            _relations);

        var staged = MySqlGraphObservedCursor.Open(
            population,
            _stagedInputs,
            [_property],
            participation,
            [owners]);

        _staged = staged;

        return staged;
    }

    /// <summary>Checks the owner occurrence and resolves its one join-backed principal projection.</summary>
    private static (GraphPrivateProofSchema.Binding Binding, GraphPrivateProofSchema.AddressProjection Projection,
        GraphKeyDescriptor Key, IProperty Property) SelectPrincipal(
            MySqlGraphWriteProtection.MaintenanceScope scope,
            GraphPrivateProofSchema.Binding binding,
            MySqlGraphWriteProtection.CurrentPage ownerPage,
            int ownerOrdinal,
            int coordinate,
            int use,
            bool reversed,
            CancellationToken cancellationToken
        )
    {
        var protection = scope.Protection;
        protection.Frame.Validate(cancellationToken);
        ownerPage.RequireRow(scope, ownerPage[ownerOrdinal]);
        var actual = GraphPrivateProofSchema.Bind(protection.Descriptor, ownerPage.Source);

        if (!ReferenceEquals(binding.Owner, actual.Owner)
            || !ReferenceEquals(binding.Source.Metadata, actual.Source.Metadata)
            || !binding.Address.SequenceEqual(actual.Address))
        {
            throw Invalid("The principal read differs from its shared private owner layout.");
        }

        var projection = GraphPrivateProofSchema.Project(actual, coordinate, use, reversed);
        var key = true switch
        {
            _ when projection.Origin is GraphPrivateProofSchema.ForeignKeyOrigin foreign && reversed => foreign.Key,
            _ when projection is
            {
                Origin: GraphPrivateProofSchema.EndpointOrigin,
                Key: { BindingKind: GraphEndpointBindingKind.PrincipalJoin } endpoint,
            } => endpoint,
            _ => throw Invalid("This private address use has no separately read principal field."),
        };

        var property = projection.Property
            ?? throw Invalid("A virtual principal coordinate has no raw mapped field.");

        return (actual, projection, key, property);
    }

    private void RequireCurrent()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _ownerPage.RequireRow(_scope, _ownerPage[_ownerOrdinal]);

        var inputs = _stagedInputs
            ?? throw new ObjectDisposedException(nameof(MySqlGraphPrivateProofPrincipalRead));

        inputs.RequireCurrent();
        _ = _stagedPage?.NativePage;
    }

    private Exception? Release(
        Exception? failure
    )
    {
        if (_disposed)
        {
            return failure;
        }

        _disposed = true;
        failure = ReleaseOwner(_staged, failure);
        failure = ReleaseOwner(_stagedInputs, failure);

        _staged = null;
        _stagedInputs = null;
        _stagedPage = null;
        _relations.Clear();

        return MySqlGraphMutationCleanup.Release(_frame.Boundary, _frame.Execution, _retained, failure);
    }

    private Exception? ReleaseOwner(
        IDisposable? owner,
        Exception? failure
    )
    {
        var cleanup = GraphReadCleanup.Capture(owner, null);

        return cleanup is null
            ? failure
            : MySqlGraphMutationCleanup.Append(_frame.Boundary, failure, cleanup);
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
