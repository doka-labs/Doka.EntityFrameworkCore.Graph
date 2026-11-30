namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Owns actual current bootstrap ranges without claiming an ordinary Host baseline.</summary>
internal sealed class MySqlGraphPrivateProofInitializationScope : IDisposable
{
    internal const string QueryTag = "doka-graph-private-proof-initialization-1";

    // WHY: EF Core's cached query translation calls CurrentRoots without a Graph parameter; the scope follows the
    // initialization's asynchronous flow, so concurrent contexts never see it.
    private static readonly AsyncLocal<MySqlGraphPrivateProofInitializationScope?> s_active = new();

    private static readonly MethodInfo s_tagMethod = typeof(EntityFrameworkQueryableExtensions)
        .GetMethods()
        .Single(method => method is
            {
                Name: nameof(EntityFrameworkQueryableExtensions.TagWith),
                IsGenericMethodDefinition: true,
            }
            && method.GetParameters()
                .Length
            == 2);

    private readonly List<OwnerBefore> _before = [];
    private readonly GraphBinding _binding;
    private readonly MySqlGraphMutationScope _frame;
    private readonly MySqlGraphHostDomainProtection.DomainRequest[] _requests;
    private readonly HashSet<ITableBase> _tables = new(ReferenceEqualityComparer.Instance);
    private bool _disposed;
    private MySqlGraphHostProofAuthority.ProofOperation? _journal;
    private bool _protected;
    private long _reserved;

    internal MySqlGraphPrivateProofInitializationScope(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphInstanceKey graphKey
    )
    {
        _frame = frame;
        _binding = binding;
        _requests = binding
            .Descriptor
            .HostReadProofs
            .Select(proof =>
                new MySqlGraphHostDomainProtection.DomainRequest(binding, proof, graphKey, []))

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var failure = GraphReadCleanup.Capture(_journal, null);
        _journal = null;
        _before.Clear();
        _tables.Clear();
        var reserved = _reserved;
        _reserved = 0;
        failure = MySqlGraphMutationCleanup.Release(_frame.Boundary, _frame.Execution, reserved, failure);
        GraphReadCleanup.Throw(failure);
    }

    internal async ValueTask ProtectAsync(
        CancellationToken cancellationToken
    )
    {
        _frame.Validate(cancellationToken);
        _frame.RequireHostBinding(_binding);
        await MySqlGraphWriteProtection
            .RequireRangeIsolationAsync(_frame, _binding, cancellationToken)
            .ConfigureAwait(false);

        var metadata = new HashSet<IEntityType>(ReferenceEqualityComparer.Instance);
        foreach (var request in _requests)
        {
            metadata.Add(request.Storage.Version.Range.Table.Metadata);
            metadata.Add(request.Storage.Incarnation.Range.Table.Metadata);

            // WHY: Collect metadata from every declared proof storage range before reserving initialization resources.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var rangeIndex = 0; rangeIndex < request.Storage.Ranges.Count; rangeIndex++)
            {
                var range = request.Storage.Ranges[rangeIndex];

                metadata.Add(range.Table.Metadata);
            }
        }

        var reserved = checked(1L
            + metadata.Count
            + _requests.Sum(request => 5L
                + request.Storage.Version.Range.Locator.Count
                + request.Storage.Incarnation.Range.Locator.Count));

        _frame.Execution.Retain(reserved);
        _reserved = reserved;
        if (_requests.Length != 0)
        {
            await MySqlGraphHostDomainProtection
                .RequireInitializationColumnsAsync(
                    _frame,
                    _requests,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        foreach (var entity in metadata.OrderBy(entity => entity.Name, StringComparer.Ordinal))
        {
            var range = new MySqlGraphHostProofStore.Range(_binding, entity, []);
            await range
                .DrainAsync(_frame, cancellationToken)
                .ConfigureAwait(false);

            var store = range.Table.Store;
            var table = _binding
                    .Context
                    .Model
                    .GetRelationalModel()
                    .FindTable(store.Name, store.Schema)
                ?? throw Invalid("An initialized dependency has no actual native table mapping.");

            _tables.Add(table);
        }

        foreach (var request in _requests)
        {
            var version = await request
                .Storage
                .Version
                .ReadCurrentAsync(_frame, cancellationToken)
                .ConfigureAwait(false);

            var incarnation = ReferenceEquals(request.Storage.Version, request.Storage.Incarnation)
                ? version
                : await request
                    .Storage
                    .Incarnation
                    .ReadCurrentAsync(_frame, cancellationToken)
                    .ConfigureAwait(false);

            _before.Add(new OwnerBefore(request, version, incarnation));
        }

        if (_before.Any(owner => owner.Version is null || owner.Incarnation is null)
            && _frame.Lease.HostProofAuthority is { ObservedEfBirth: true, IsRetired: false } authority
            && _frame.NativeFrame is { } registration)
        {
            _journal = authority.BeginProofOperation(registration, _frame.Execution);
        }

        _protected = true;
    }

    internal IDisposable Activate()
    {
        RequireProtected();
        var previous = s_active.Value;
        s_active.Value = this;

        return new Activation(this, previous);
    }

    internal void RequireCurrent(
        MySqlGraphMutationScope frame,
        GraphBinding binding
    )
    {
        RequireProtected();
        if (!ReferenceEquals(frame, _frame)
            || !ReferenceEquals(binding, _binding)
            || !ReferenceEquals(s_active.Value, this))
        {
            throw Invalid("A current initializer root requires its actual protected operation owner.");
        }

        frame.Validate(frame.Execution.CancellationToken);
    }

    internal IQueryable Query(
        IQueryable root
    )
    {
        RequireCurrent(_frame, _binding);

        return root.Provider.CreateQuery(
            Expression.Call(
                s_tagMethod.MakeGenericMethod(root.ElementType),
                root.Expression,
                Expression.Constant(QueryTag)));
    }

    /// <summary>Substitutes only actual held table roots after the configured Host translation pipeline.</summary>
    internal static Expression CurrentRoots(
        Expression query,
        DbContext context
    )
    {
        var owner = s_active.Value ?? throw Invalid("A private query marker has no active initialization owner.");
        owner.RequireCurrent(owner._frame, owner._binding);
        if (!ReferenceEquals(context, owner._frame.Lease.Context))
        {
            throw Invalid("The initializer query belongs to another actual context.");
        }

        return new CurrentRootVisitor(owner, context.GetService<ISqlGenerationHelper>()).Visit(query);
    }

    internal async ValueTask PublishCreatedOwnersAsync(
        CancellationToken cancellationToken
    )
    {
        RequireCurrent(_frame, _binding);
        if (_journal is null)
        {
            return;
        }

        // WHY: Keep the List enumerator checks across native read awaits; disposing this initialization clears
        // _before.
        // ReSharper disable once ForeachCanBePartlyConvertedToQueryUsingAnotherGetEnumerator
        foreach (var before in _before)
        {
            if (before.Version is not null
                && before.Incarnation is not null)
            {
                continue;
            }

            var version = await before
                    .Request
                    .Storage
                    .Version
                    .ReadCurrentAsync(_frame, cancellationToken)
                    .ConfigureAwait(false)
                ?? throw Invalid("Initialization did not create its selected version owner.");

            var incarnation = ReferenceEquals(before.Request.Storage.Version, before.Request.Storage.Incarnation)
                ? version
                : await before
                    .Request
                    .Storage
                    .Incarnation
                    .ReadCurrentAsync(_frame, cancellationToken)
                    .ConfigureAwait(false)
                ?? throw Invalid("Initialization did not create its selected incarnation owner.");

            _journal.RememberWithoutBaseline(
                before.Request.Binding.Descriptor,
                before.Request.Proof,
                version,
                incarnation);
        }
    }

    internal void Complete(
        MySqlGraphMutationScope frame
    ) => _journal?.Complete(frame);

    internal MySqlGraphMutationReconciliation ReconcileRollback(
        MySqlGraphMutationScope frame,
        MySqlGraphMutationBoundary boundary,
        MySqlGraphMutationWitness witness,
        MySqlGraphMutationReconciliation protection
    )
    {
        if (_journal is null
            || protection is MySqlGraphMutationReconciliation.NativeHostAborted)
        {
            return protection;
        }

        return _journal.Restore(frame, boundary, witness, protection)
            ? MySqlGraphMutationReconciliation.ProtectedPrefixRestored
            : MySqlGraphMutationReconciliation.Unverified;
    }

    private void RequireProtected()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_protected)
        {
            throw Invalid("The initializer has not closed its complete actual native ranges.");
        }
    }

    private static GraphQueryException Invalid(
        string message
    ) => new(GraphQueryFailureReason.IncompatibleReadView, message);

    private sealed record OwnerBefore(
        MySqlGraphHostDomainProtection.DomainRequest Request,
        MySqlGraphHostProofStore.CurrentComponent? Version,
        MySqlGraphHostProofStore.CurrentComponent? Incarnation
    );

    private sealed class Activation : IDisposable
    {
        private readonly MySqlGraphPrivateProofInitializationScope _owner;
        private readonly MySqlGraphPrivateProofInitializationScope? _previous;

        public Activation(
            MySqlGraphPrivateProofInitializationScope owner,
            MySqlGraphPrivateProofInitializationScope? previous
        )
        {
            _owner = owner;
            _previous = previous;
        }

        public void Dispose()
        {
            if (!ReferenceEquals(s_active.Value, _owner))
            {
                throw Invalid("The current initializer translation owner changed during its protected operation.");
            }

            s_active.Value = _previous;
        }
    }

    private sealed class CurrentRootVisitor : ExpressionVisitor
    {
        private readonly ISqlGenerationHelper _helper;
        private readonly MySqlGraphPrivateProofInitializationScope _owner;

        private readonly Dictionary<SelectExpression, SelectExpression> _selects;

        public CurrentRootVisitor(
            MySqlGraphPrivateProofInitializationScope owner,
            ISqlGenerationHelper helper
        )
        {
            _owner = owner;
            _helper = helper;
            _selects = new Dictionary<SelectExpression, SelectExpression>(ReferenceEqualityComparer.Instance);
        }

        protected override Expression VisitExtension(
            Expression node
        )
        {
            if (node is ShapedQueryExpression shaped)
            {
                var query = Visit(shaped.QueryExpression);
                var shaper = Visit(shaped.ShaperExpression);

                return shaped.Update(query, shaper);
            }

            if (node is SelectExpression select)
            {
                var currentSelect = (SelectExpression)base.VisitExtension(select);
                if (!ReferenceEquals(select, currentSelect))
                {
                    _selects.Add(select, currentSelect);
                }

                return currentSelect;
            }

            if (node is ProjectionBindingExpression { QueryExpression: SelectExpression original } binding
                && _selects.TryGetValue(original, out var updated))
            {
                return binding.ProjectionMember is { } member
                    ? new ProjectionBindingExpression(updated, member, binding.Type)
                    : new ProjectionBindingExpression(updated, binding.Index!.Value, binding.Type);
            }

            if (node is not TableExpression table)
            {
                return base.VisitExtension(node);
            }

            _owner.RequireCurrent(_owner._frame, _owner._binding);
            if (!_owner._tables.Contains(table.Table))
            {
                throw Invalid("A current initializer predicate reads a table outside its held native closure.");
            }

            var columns = table.Table.Columns.Select(column => _helper.DelimitIdentifier(column.Name));
            var sql = $$"""
                SELECT {{string.Join(", ", columns)}} FROM {{
                    _helper.DelimitIdentifier(table.Table.Name, table.Table.Schema)
                }} LOCK IN SHARE MODE
                """;

            TableExpressionBase current = new FromSqlExpression(
                table.Alias,
                table.Table,
                sql,
                Expression.Constant(Array.Empty<object>()));

            // WHY: Reapply table-root annotations one at a time while replacing its SQL expression.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var annotation in table.GetAnnotations())
            {
                current = current.AddAnnotation(annotation.Name, annotation.Value);
            }

            return current;
        }
    }
}
