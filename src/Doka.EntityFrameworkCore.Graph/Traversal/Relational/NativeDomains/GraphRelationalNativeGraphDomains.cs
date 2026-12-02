namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Owns bounded native comparisons for selected virtual text coordinates in one graph request.</summary>
/// <remarks>Pure nontext coordinates retain their existing expression and allocation path.</remarks>
internal sealed class GraphRelationalNativeGraphDomains
{
    private readonly GraphModelDescriptor _definition;
    private readonly Dictionary<GraphKeyComponentDescriptor, GraphNativeValueFacts> _facts = [];
    private readonly GraphInstanceKey _graphKey;
    private readonly Dictionary<(GraphKeyComponentDescriptor, GraphKeyComponentDescriptor), Expression> _pairs = [];
    private readonly GraphRelationalReadPlatform _platform;
    private readonly Dictionary<GraphKeyComponentDescriptor, Expression> _predicates = [];
    private readonly HashSet<Expression> _roots = new(ReferenceEqualityComparer.Instance);
    private readonly GraphRelationalReadSession _session;

    private GraphRelationalNativeGraphDomains(
        GraphRelationalReadSession session,
        GraphModelDescriptor definition,
        GraphInstanceKey graphKey,
        GraphRelationalReadPlatform platform
    )
    {
        _session = session;
        _definition = definition;
        _graphKey = graphKey;
        _platform = platform;
    }

    internal IReadOnlySet<Expression> KnownRoots => _roots;

    /// <summary>Qualifies only requested virtual text families before a membership predicate can execute.</summary>
    internal static async ValueTask<GraphRelationalNativeGraphDomains?> OpenAsync(
        GraphRelationalReadSession session,
        GraphModelDescriptor definition,
        GraphInstanceKey graphKey,
        GraphRelationalReadPlatform platform,
        CancellationToken cancellationToken,
        GraphSourceDescriptor? selectedSource = null
    )
    {
        GraphRelationalNativeGraphDomains? result = null;

        // WHY: Keep ordered index access to qualify configured native domains in their frozen source order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < definition.Sources.Count; index++)
        {
            var source = definition.Sources[index];

            if ((!Structural(source) && !ReferenceEquals(source, selectedSource))
                || !Needs(source)
                || !NeedsNativeAlias(source, graphKey))
            {
                continue;
            }

            result ??= new GraphRelationalNativeGraphDomains(session, definition, graphKey, platform);
            await result
                .PrepareSourceAsync(source, cancellationToken)
                .ConfigureAwait(false);
        }

        return result;
    }

    /// <summary>Joins an explicitly selected feature source without activating unrelated temporal sources.</summary>
    internal async Task PrepareSourceAsync(
        GraphSourceDescriptor source,
        CancellationToken cancellationToken
    )
    {
        if (!Needs(source))
        {
            return;
        }

        var key = source.GraphKey!;
        var values = _graphKey.Split(key);

        for (var index = 0; index < key.Components.Count; index++)
        {
            var component = key.Components[index];

            if (!Needs(component)
                || Exact(component, values[index])
                || _predicates.ContainsKey(component))
            {
                continue;
            }

            var facts = await _session
                .QualifyWorkspaceCoordinateAsync(_definition, component, cancellationToken)
                .ConfigureAwait(false);

            _session.Validate(_session.Execution, cancellationToken);
            _facts.Add(component, facts);
            _predicates.Add(component, Equality(component.Literal!.Value, values[index], facts));
        }
    }

    /// <summary>Builds native scope using only comparisons prepared by this current logical request.</summary>
    private Expression Predicate(
        GraphSourceDescriptor source,
        Expression row,
        GraphInstanceKey graphKey
    )
    {
        if (source.GraphKey is not { } key)
        {
            return Expression.Constant(true);
        }

        var values = graphKey.Split(key);

        return GraphRelationalProjection.EqualComponents(
            key,
            row,
            values,
            component => Exact(component, values[component.Index])
                ? null
                : Resolve(component));
    }

    /// <summary>Marks selected lazy features until their actual native graph family has been prepared.</summary>
    internal static Expression ScopePredicate(
        GraphSourceDescriptor source,
        Expression row,
        GraphInstanceKey graphKey,
        GraphRelationalNativeGraphDomains? domains
    )
    {
        if (domains is not null)
        {
            return domains.Predicate(source, row, graphKey);
        }

        if (source.GraphKey is not { } key)
        {
            return Expression.Constant(true);
        }

        var values = graphKey.Split(key);

        return GraphRelationalProjection.EqualComponents(
            key,
            row,
            values,
            component => Needs(component) && !Exact(component, values[component.Index])
                ? new Comparison(component, null)
                : null);
    }

    /// <summary>Resolves selected lazy markers before EF sees an executing query.</summary>
    internal static IQueryable Bind(
        IQueryable query,
        GraphRelationalNativeGraphDomains? domains
    )
    {
        var expression = new Bindings(domains).Visit(query.Expression);

        return ReferenceEquals(expression, query.Expression)
            ? query
            : query.Provider.CreateQuery(expression);
    }

    /// <summary>Preserves the same graph-coordinate family when two selected owner scopes are joined.</summary>
    internal static Expression EqualScopes(
        GraphKeyDescriptor first,
        Expression left,
        GraphKeyDescriptor second,
        Expression right
    )
    {
        Expression result = Expression.Constant(true);

        for (var index = 0; index < first.Components.Count; index++)
        {
            var one = first.Components[index];
            var two = second.Components[index];
            var equal = Needs(one) && Needs(two) && !Exact(one, two.Literal!.Value)
                ? new Comparison(one, two)
                : GraphRelationalCanonicalIdentity.Equal(one, left, two, right);

            result = Expression.AndAlso(result, equal);
        }

        return result;
    }

    private Expression? Resolve(
        GraphKeyComponentDescriptor component
    )
    {
        if (!Needs(component))
        {
            return null;
        }

        return _predicates.TryGetValue(component, out var predicate)
            ? predicate
            : new Comparison(component, null);
    }

    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    private Expression Equality(
        object? literal,
        object? value,
        GraphNativeValueFacts facts
    )
    {
        var context = _session.Context;
        var mapping = facts.Mapping
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The virtual graph coordinate has no qualified actual parameter codec.");

        var sql = context.GetService<ISqlGenerationHelper>();
        var collation = _platform.WorkspaceDialect.CollationSql(facts, sql);

        if (string.IsNullOrEmpty(collation))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "A virtual text graph coordinate requires an observed native collation.");
        }

        using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        var left = mapping.CreateParameter(command, "dg_domain_literal", literal, false);
        var right = mapping.CreateParameter(command, "dg_domain_scope", value, false);
        var truth = context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(bool))
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The native provider has no Boolean scalar result mapping.");

        // WHY: Two parameters have no source column to contribute its collation. A closed scalar
        // SQL relation supplies the observed family explicitly and returns a row only for native equality.
        // No CAST narrows a value, no CLR equality folds an alias, and no Host entity SQL is introduced.
        // WHY: Stable format slots let EF uniquify typed parameters when graph scopes compose.
        // Per-call random SQL names would also create a new EF query-cache shape on every alias lookup.
        var comparison = $$"""
            SELECT {{truth.GenerateSqlLiteral(true)}} AS {{sql.DelimitIdentifier("Value")}}
            WHERE {0}{{collation}} = {1}{{collation}}
            """;

        var query = context.Database.SqlQueryRaw<bool>(comparison, left, right);
        _roots.Add(query.Expression);

        return GraphRelationalSourceQuery.Any(query);
    }

    private Expression Resolve(
        Comparison comparison
    )
    {
        if (comparison.Second is not { } second)
        {
            return _predicates.TryGetValue(comparison.First, out var predicate)
                ? predicate
                : throw Unprepared();
        }

        var pair = (comparison.First, second);

        if (_pairs.TryGetValue(pair, out var known))
        {
            return known;
        }

        if (!_facts.TryGetValue(comparison.First, out var facts)
            && !_facts.TryGetValue(second, out facts))
        {
            throw Unprepared();
        }

        var result = Equality(comparison.First.Literal!.Value, second.Literal!.Value, facts);
        _pairs.Add(pair, result);

        return result;
    }

    private static GraphQueryException Unprepared() => new(
        GraphQueryFailureReason.QualificationUndetermined,
        "A virtual text graph coordinate requires its prepared native family before participation.");

    internal static bool Needs(
        GraphSourceDescriptor source
    )
    {
        if (source.GraphKey is not { } key)
        {
            return false;
        }

        // WHY: Keep ordered index access to stop at the first component requiring native equality.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < key.Components.Count; index++)
        {
            if (Needs(key.Components[index]))
            {
                return true;
            }
        }

        return false;
    }

    private static bool NeedsNativeAlias(
        GraphSourceDescriptor source,
        GraphInstanceKey graphKey
    )
    {
        var key = source.GraphKey!;
        var values = graphKey.Split(key);

        // WHY: Keep ordered index access to compare each key component with its corresponding supplied value.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < key.Components.Count; index++)
        {
            if (Needs(key.Components[index])
                && !Exact(key.Components[index], values[index]))
            {
                return true;
            }
        }

        return false;
    }

    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    private static bool Exact(
        GraphKeyComponentDescriptor component,
        object? value
    ) => component.Converter is null
        && component.ClrType == typeof(string)
        && component.Literal?.Value is string literal
        && value is string text
        && StringComparer.Ordinal.Equals(literal, text);

    private static bool Needs(
        GraphKeyComponentDescriptor component
    ) => component.Property is null
        && (component.NativeValue?.ProviderClrType ?? component.Converter?.ProviderClrType ?? component.ClrType)
        == typeof(string);

    private static bool Structural(
        GraphSourceDescriptor source
    ) => source.Kind is GraphSourceKind.Instance
        or GraphSourceKind.Node
        or GraphSourceKind.HostNode
        or GraphSourceKind.Edge;

    private sealed class Bindings : ExpressionVisitor
    {
        private readonly GraphRelationalNativeGraphDomains? _domains;

        public Bindings(
            GraphRelationalNativeGraphDomains? domains
        )
        {
            _domains = domains;
        }

        protected override Expression VisitExtension(
            Expression node
        ) => node is Comparison comparison
            ? _domains?.Resolve(comparison) ?? throw Unprepared()
            : base.VisitExtension(node);
    }

    /// <summary>Cannot reduce or execute; only the qualified current-domain binder can replace this marker.</summary>
    private sealed class Comparison : Expression
    {
        public Comparison(
            GraphKeyComponentDescriptor first,
            GraphKeyComponentDescriptor? second
        )
        {
            First = first;
            Second = second;
        }

        internal GraphKeyComponentDescriptor First { get; }
        internal GraphKeyComponentDescriptor? Second { get; }
        public override ExpressionType NodeType => ExpressionType.Extension;
        public override Type Type => typeof(bool);

        protected override Expression VisitChildren(
            ExpressionVisitor visitor
        ) => this;
    }
}
