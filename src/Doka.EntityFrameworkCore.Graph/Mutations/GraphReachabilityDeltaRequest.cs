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
        GraphSelfPairs selfPairs,
        DateTime? asOfUtc = null
    )
    {
        Binding = previous.Binding;
        Options = options;
        ExplicitStructural = structural;
        SourcePredicate = sources;
        TargetPredicate = targets;
        SelfPairs = selfPairs;
        AsOfUtc = asOfUtc;
    }

    internal GraphMutationBinding<TGraphKey> Binding { get; }
    internal GraphQueryOptions? Options { get; }
    internal bool ExplicitStructural { get; }
    internal DateTime? AsOfUtc { get; }
    internal GraphSelfPairs SelfPairs { get; }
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
            SelfPairs,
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
        SelfPairs);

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
            SelfPairs,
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
            SelfPairs,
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
            SelfPairs,
            AsOfUtc);
    }

    /// <summary>Includes source-equals-target pairs in the selected relation.</summary>
    /// <returns>A new immutable request.</returns>
    /// <exception cref="InvalidOperationException">
    /// The request already includes only cyclic self pairs through <see cref="IncludingCyclicSelfPairs" />.
    /// </exception>
    public GraphReachabilityDeltaRequest<TGraphKey, TNodeKey> IncludingSelfPairs() => Include(GraphSelfPairs.All);

    /// <summary>
    /// Includes a source-equals-target pair in the initial and final relation only when a path of at least one edge
    /// returns to the node.
    /// </summary>
    /// <returns>A new immutable request.</returns>
    /// <remarks>
    /// A self pair appears as added when a mutation group closes such a path, through a self edge or a cycle, and as
    /// removed when the group opens the last one. A selected node without such a path before and after the group
    /// yields no self pair. All other pairs are unchanged.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// The request already includes every self pair through <see cref="IncludingSelfPairs" />.
    /// </exception>
    public GraphReachabilityDeltaRequest<TGraphKey, TNodeKey> IncludingCyclicSelfPairs()
        => Include(GraphSelfPairs.Cyclic);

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

    private GraphReachabilityDeltaRequest<TGraphKey, TNodeKey> Include(
        GraphSelfPairs selfPairs
    )
    {
        if (SelfPairs is not GraphSelfPairs.Excluded
            && SelfPairs != selfPairs)
        {
            throw new InvalidOperationException(
                "A reachability delta includes either every self pair or only cyclic self pairs, not both.");
        }

        return new GraphReachabilityDeltaRequest<TGraphKey, TNodeKey>(
            this,
            Options,
            ExplicitStructural,
            SourcePredicate,
            TargetPredicate,
            selfPairs,
            AsOfUtc);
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
