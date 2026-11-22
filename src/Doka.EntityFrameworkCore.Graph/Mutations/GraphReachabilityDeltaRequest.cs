namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Selects the exact initial and final structural relation of one bound mutation group.</summary>
/// <typeparam name="TGraphKey">The complete graph key.</typeparam>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
[PublicAPI]
public sealed class GraphReachabilityDeltaRequest<TGraphKey, TNodeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    internal GraphReachabilityDeltaRequest(
        GraphMutationBinding<TGraphKey> binding
    )
    {
        Binding = binding;
        ExplicitStructural = binding.ExplicitStructural;
        AsOfUtc = binding.AsOfUtc;
    }

    private GraphReachabilityDeltaRequest(
        GraphReachabilityDeltaRequest<TGraphKey, TNodeKey> previous,
        GraphQueryOptions? options,
        bool structural,
        Expression<Func<NodeReference<TGraphKey, TNodeKey>, bool>>? sources,
        Expression<Func<NodeReference<TGraphKey, TNodeKey>, bool>>? targets,
        bool self,
        DateTime? asOfUtc = null
    )
    {
        Binding = previous.Binding;
        Options = options;
        ExplicitStructural = structural;
        SourcePredicate = sources;
        TargetPredicate = targets;
        IncludeSelf = self;
        AsOfUtc = asOfUtc;
    }

    internal GraphMutationBinding<TGraphKey> Binding { get; }
    internal GraphQueryOptions? Options { get; }
    internal bool ExplicitStructural { get; }
    internal DateTime? AsOfUtc { get; }
    internal bool IncludeSelf { get; }
    internal Expression<Func<NodeReference<TGraphKey, TNodeKey>, bool>>? SourcePredicate { get; }
    internal Expression<Func<NodeReference<TGraphKey, TNodeKey>, bool>>? TargetPredicate { get; }

    /// <summary>Selects additional execution limits capped by Host policy.</summary>
    /// <param name="options">The independently optional call limits.</param>
    /// <returns>A new immutable request.</returns>
    public GraphReachabilityDeltaRequest<TGraphKey, TNodeKey> WithQueryOptions(
        GraphQueryOptions options
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        _ = GraphQueryOptions.Resolve(options, Binding.HostBinding.QueryDefaults, Binding.HostBinding.QueryLimits);

        return new GraphReachabilityDeltaRequest<TGraphKey, TNodeKey>(
            this,
            options,
            ExplicitStructural,
            SourcePredicate,
            TargetPredicate,
            IncludeSelf,
            AsOfUtc);
    }

    /// <summary>Selects structural reachability without temporal interpretation.</summary>
    /// <returns>A new immutable request.</returns>
    public GraphReachabilityDeltaRequest<TGraphKey, TNodeKey> Structural() => new(
        this,
        Options,
        true,
        SourcePredicate,
        TargetPredicate,
        IncludeSelf);

    /// <summary>Selects the same explicit availability instant for both exact relation captures.</summary>
    /// <param name="instant">The input instant interpreted once without reducing its precision.</param>
    /// <returns>A new immutable delta request.</returns>
    public GraphReachabilityDeltaRequest<TGraphKey, TNodeKey> AsOf(
        DateTime instant
    )
    {
        Binding.Validate();
        var utc = (Binding.Descriptor.TimePolicy ?? GraphTimePolicy.Ticks).ToUtc(instant);

        return new GraphReachabilityDeltaRequest<TGraphKey, TNodeKey>(
            this,
            Options,
            false,
            SourcePredicate,
            TargetPredicate,
            IncludeSelf,
            utc);
    }

    /// <summary>Selects an offset-bearing availability instant for both exact relation captures.</summary>
    /// <param name="instant">The definite input moment.</param>
    /// <returns>A new immutable delta request.</returns>
    public GraphReachabilityDeltaRequest<TGraphKey, TNodeKey> AsOf(
        DateTimeOffset instant
    ) => AsOf(instant.UtcDateTime);

    /// <summary>Filters source pairs without changing mutation scope or intermediate traversal.</summary>
    /// <param name="predicate">The qualified source-reference predicate.</param>
    /// <returns>A new immutable request.</returns>
    public GraphReachabilityDeltaRequest<TGraphKey, TNodeKey> Sources(
        Expression<Func<NodeReference<TGraphKey, TNodeKey>, bool>> predicate
    )
    {
        ArgumentNullException.ThrowIfNull(predicate);

        return new GraphReachabilityDeltaRequest<TGraphKey, TNodeKey>(
            this,
            Options,
            ExplicitStructural,
            Combine(SourcePredicate, predicate),
            TargetPredicate,
            IncludeSelf,
            AsOfUtc);
    }

    /// <summary>Filters target pairs without pruning intermediate traversal.</summary>
    /// <param name="predicate">The qualified target-reference predicate.</param>
    /// <returns>A new immutable request.</returns>
    public GraphReachabilityDeltaRequest<TGraphKey, TNodeKey> Targets(
        Expression<Func<NodeReference<TGraphKey, TNodeKey>, bool>> predicate
    )
    {
        ArgumentNullException.ThrowIfNull(predicate);

        return new GraphReachabilityDeltaRequest<TGraphKey, TNodeKey>(
            this,
            Options,
            ExplicitStructural,
            SourcePredicate,
            Combine(TargetPredicate, predicate),
            IncludeSelf,
            AsOfUtc);
    }

    /// <summary>Includes source-equals-target pairs in the selected relation.</summary>
    /// <returns>A new immutable request.</returns>
    public GraphReachabilityDeltaRequest<TGraphKey, TNodeKey> IncludingSelfPairs() => new(
        this,
        Options,
        ExplicitStructural,
        SourcePredicate,
        TargetPredicate,
        true,
        AsOfUtc);

    internal void RequireBinding(
        GraphMutationBinding<TGraphKey> binding
    )
    {
        Binding.Validate();
        binding.Validate();

        if (!ReferenceEquals(Binding.Context, binding.Context)
            || !ReferenceEquals(Binding.Descriptor, binding.Descriptor)
            || !Binding.HostBinding.ReferenceDomain.Equals(binding.HostBinding.ReferenceDomain))
        {
            throw new ArgumentException("The delta request must retain its complete graph domain and rental.");
        }
    }

    private static Expression<Func<NodeReference<TGraphKey, TNodeKey>, bool>> Combine(
        Expression<Func<NodeReference<TGraphKey, TNodeKey>, bool>>? previous,
        Expression<Func<NodeReference<TGraphKey, TNodeKey>, bool>> next
    ) => previous is null
        ? next
        : Expression.Lambda<Func<NodeReference<TGraphKey, TNodeKey>, bool>>(
            Expression.AndAlso(
                previous.Body,
                GraphQueryExpression.Replace(next.Body, next.Parameters[0], previous.Parameters[0])),
            previous.Parameters);
}
