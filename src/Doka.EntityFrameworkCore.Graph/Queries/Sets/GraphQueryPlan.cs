namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Describes one immutable relational pipeline without opening its borrowed host context.</summary>
internal sealed class GraphQueryPlan<TResult>
{
    private readonly Func<GraphQueryRelation<TResult>>? _describe;
    private readonly Func<SetQueryOperation, GraphSupport> _inspect;
    private readonly Func<IQueryable, GraphSupport>? _inspectHost;
    private readonly Func<string>? _keyFingerprint;
    private readonly Lazy<string>? _mappingFingerprint;
    private readonly Func<GraphQueryReadContext, CancellationToken, ValueTask<GraphQueryRelation<TResult>>> _open;
    private readonly Func<IQueryable, GraphQueryReadContext, CancellationToken, ValueTask>? _prepareHost;
    private readonly Func<IQueryable, GraphQueryReadContext, CancellationToken, ValueTask>? _prepareResult;
    private readonly string _rootPositionBinding;
    private readonly Action<bool> _validate;

    // WHY: This is an identity token whose owner type differs per caller; it is only compared by reference.
    internal GraphQueryPlan(
        GraphQueryOptions options,
        object bindingIdentity,
        IQueryProvider hostProvider,
        string rootPositionBinding,
        IReadOnlyList<LambdaExpression> positionExpressions,
        Action<bool> validate,
        Func<SetQueryOperation, GraphSupport> inspect,
        Func<GraphQueryReadContext, CancellationToken, ValueTask<GraphQueryRelation<TResult>>> open,
        Lazy<string>? mappingFingerprint = null,
        Func<IQueryable, GraphSupport>? inspectHost = null,
        Func<IQueryable, GraphQueryReadContext, CancellationToken, ValueTask>? prepareHost = null,
        Func<IQueryable, GraphQueryReadContext, CancellationToken, ValueTask>? prepareResult = null,
        Func<GraphQueryRelation<TResult>>? describe = null,
        Func<string>? keyFingerprint = null,
        GraphQueryExistential<TResult>? existential = null
    )
    {
        Options = options;
        BindingIdentity = bindingIdentity;
        HostProvider = hostProvider;
        _rootPositionBinding = rootPositionBinding;
        _mappingFingerprint = mappingFingerprint;
        _inspectHost = inspectHost;
        _prepareHost = prepareHost;
        _prepareResult = prepareResult;
        _describe = describe;
        _keyFingerprint = keyFingerprint;
        PositionExpressions = positionExpressions;
        _validate = validate;
        _inspect = inspect;
        _open = open;
        Existential = existential;
    }

    internal GraphQueryExistential<TResult>? Existential { get; }

    internal GraphQueryOptions Options { get; }

    // WHY: This is an identity token whose owner type differs per caller; it is only compared by reference.
    internal object BindingIdentity { get; }
    private IQueryProvider HostProvider { get; }

    internal string RootPositionBinding => _rootPositionBinding
        + (_mappingFingerprint?.Value ?? "")
        + (_keyFingerprint?.Invoke() ?? "");

    internal IReadOnlyList<LambdaExpression> PositionExpressions { get; }
    internal void Validate() => _validate(false);

    /// <summary>Checks every contributing result root before referencing a relation twice in one statement.</summary>
    internal void RequireRepeatedReferences() => _validate(true);

    internal GraphSupport InspectSupport(
        SetQueryOperation operation
    ) => _inspect(operation);

    internal async ValueTask<GraphQueryRelation<TResult>> OpenAsync(
        GraphQueryReadContext context,
        CancellationToken cancellationToken
    )
    {
        var relation = await _open(context, cancellationToken)
            .ConfigureAwait(false);

        if (_prepareResult is not null)
        {
            await _prepareResult(relation.Query, context, cancellationToken)
                .ConfigureAwait(false);
        }

        return relation;
    }

    internal GraphQueryRelation<TResult> Describe()
    {
        Validate();

        return _describe?.Invoke()
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "The query has no qualified metadata-only result description.");
    }

    /// <summary>Retains only a specialization proved compatible with the complete composed description.</summary>
    internal GraphQueryPlan<TResult> WithExistential(
        GraphQueryExistential<TResult>? existential
    )
    {
        if (ReferenceEquals(Existential, existential))
        {
            return this;
        }

        return new GraphQueryPlan<TResult>(
            Options,
            BindingIdentity,
            HostProvider,
            _rootPositionBinding,
            PositionExpressions,
            _validate,
            _inspect,
            _open,
            _mappingFingerprint,
            _inspectHost,
            _prepareHost,
            _prepareResult,
            _describe,
            _keyFingerprint,
            existential);
    }

    internal GraphQueryPlan<T> Map<T>(
        Func<GraphQueryRelation<TResult>, GraphQueryRelation<T>> transform,
        params LambdaExpression[] expressions
    ) => Compose(
        (relation, context, cancellationToken) =>
        {
            context.Validate(cancellationToken);

            return ValueTask.FromResult(transform(relation));
        },
        transform,
        expressions);

    internal GraphQueryPlan<T> Compose<T>(
        Func<GraphQueryRelation<TResult>, GraphQueryReadContext, CancellationToken,
            ValueTask<GraphQueryRelation<T>>> transform,
        Func<GraphQueryRelation<TResult>, GraphQueryRelation<T>> describeTransform,
        params LambdaExpression[] expressions
    )
    {
        async ValueTask<GraphQueryRelation<T>> Open(
            GraphQueryReadContext context,
            CancellationToken cancellationToken
        )
        {
            var relation = await _open(context, cancellationToken)
                .ConfigureAwait(false);

            return await transform(relation, context, cancellationToken)
                .ConfigureAwait(false);
        }

        return new GraphQueryPlan<T>(
            Options,
            BindingIdentity,
            HostProvider,
            _rootPositionBinding,
            PositionExpressions
                .Concat(expressions)
                .ToArray(),
            _validate,
            _inspect,
            Open,
            _mappingFingerprint,
            _inspectHost,
            _prepareHost,
            _prepareResult,
            () => describeTransform(Describe()),
            _keyFingerprint);
    }

    internal GraphQueryPlan<TResult> DependOn<T>(
        GraphQueryPlan<T> dependency
    )
    {
        void ValidateDependency(
            bool repeated
        )
        {
            _validate(repeated);
            dependency._validate(repeated);
        }

        var fingerprint = new Lazy<string>(() => (_mappingFingerprint?.Value ?? "")
            + (dependency._mappingFingerprint?.Value ?? ""));

        string KeyFingerprint() => (_keyFingerprint?.Invoke() ?? "") + (dependency._keyFingerprint?.Invoke() ?? "");

        return new GraphQueryPlan<TResult>(
            Options,
            BindingIdentity,
            HostProvider,
            _rootPositionBinding,
            PositionExpressions
                .Append(Expression.Lambda(Expression.Constant(dependency._rootPositionBinding)))
                .ToArray(),
            ValidateDependency,
            operation => GraphQueryQualification.Combine(
                InspectSupport(operation),
                dependency.InspectSupport(operation)),
            _open,
            fingerprint,
            _inspectHost,
            _prepareHost,
            _prepareResult,
            _describe,
            KeyFingerprint);
    }

    internal GraphQueryPlan<TResult> WithHost<T>(
        IQueryable<T> source
    )
    {
        RequireHost(source);

        GraphSupport InspectHost() => _inspectHost?.Invoke(source)
            ?? new GraphSupport(
                GraphSupportStatus.Unsupported,
                [new GraphSupportRequirement("NativeHostCompositionRequired")]);

        async ValueTask<GraphQueryRelation<TResult>> Open(
            GraphQueryReadContext context,
            CancellationToken cancellationToken
        )
        {
            GraphQueryQualification.EnsureExecutable(InspectHost());

            if (_prepareHost is null)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.UnsupportedCombination,
                    "The provider cannot qualify Host sources inside this graph read view.");
            }

            await _prepareHost(source, context, cancellationToken)
                .ConfigureAwait(false);

            return await _open(context, cancellationToken)
                .ConfigureAwait(false);
        }

        return new GraphQueryPlan<TResult>(
            Options,
            BindingIdentity,
            HostProvider,
            _rootPositionBinding,
            PositionExpressions,
            _validate,
            operation => GraphQueryQualification.Combine(InspectSupport(operation), InspectHost()),
            Open,
            _mappingFingerprint,
            _inspectHost,
            _prepareHost,
            _prepareResult,
            _describe,
            _keyFingerprint);
    }

    /// <summary>Opens an existence-specialized graph source before the full pair relation is produced.</summary>
    internal GraphQueryPlan<THost> ComposeHostExistence<THost>(
        IQueryable<THost> source,
        Expression<Func<THost, TResult, bool>> predicate
    )
    {
        var host = WithHost(source);

        if (Existential is null)
        {
            return host.Map(
                relation => GraphQueryRelation
                    .Host(source, relation.AscendingNullsFirst)
                    .WhereExists(relation, predicate),
                Expression.Lambda(source.Expression),
                predicate);
        }

        async ValueTask<GraphQueryRelation<THost>> Open(
            GraphQueryReadContext context,
            CancellationToken cancellationToken
        )
        {
            if (_prepareHost is null)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.UnsupportedCombination,
                    "The provider cannot qualify Host sources inside this graph read view.");
            }

            GraphQueryQualification.EnsureExecutable(host.InspectSupport(context.Operation));
            await _prepareHost(source, context, cancellationToken)
                .ConfigureAwait(false);

            var relation = Existential is { } candidate
                ? await candidate
                    .TryOpenAsync(predicate, context, cancellationToken)
                    .ConfigureAwait(false)
                : null;

            relation ??= await _open(context, cancellationToken)
                .ConfigureAwait(false);

            return GraphQueryRelation
                .Host(source, relation.AscendingNullsFirst)
                .WhereExists(relation, predicate);
        }

        return new GraphQueryPlan<THost>(
            Options,
            BindingIdentity,
            HostProvider,
            _rootPositionBinding,
            PositionExpressions
                .Concat(new[] { Expression.Lambda(source.Expression), predicate })
                .ToArray(),
            _validate,
            host._inspect,
            Open,
            _mappingFingerprint,
            _inspectHost,
            _prepareHost,
            _prepareResult,
            () => GraphQueryRelation
                .Host(
                    source,
                    Describe()
                        .AscendingNullsFirst)
                .WhereExists(Describe(), predicate),
            _keyFingerprint);
    }

    internal void RequireHost<T>(
        IQueryable<T> source
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        Validate();

        if (!ReferenceEquals(source.Provider, HostProvider))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "A composed Host query must belong to the same borrowed DbContext.");
        }
    }

    internal void RequireGraph<T>(
        GraphQueryPlan<T> source
    )
    {
        Validate();
        source.Validate();

        if (!ReferenceEquals(BindingIdentity, source.BindingIdentity)
            || !Options.Equals(source.Options))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "Composed graph sources require the same host rental and effective query budgets.");
        }
    }
}
