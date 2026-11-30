namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Supplies original-edge structure without an entity, physical locator or implicit payload.</summary>
/// <typeparam name="TNodeKey">The complete mapped node-key type.</typeparam>
/// <param name="Source">The source key in this graph instance.</param>
/// <param name="Target">The target key in this graph instance.</param>
/// <param name="Kind">The explicit kind, or omission for a fixed directed or undirected definition.</param>
[PublicAPI]
public sealed record EdgeInput<TNodeKey>(
    TNodeKey Source,
    TNodeKey Target,
    EdgeKind? Kind = null
)
    where TNodeKey : notnull;

/// <summary>Identifies a typed mutation binding independently of its graph-key type.</summary>
internal abstract class GraphMutationBinding
{
    private protected GraphMutationBinding() { }
}

/// <summary>Retains the rental, qualified instance and resolved budgets for one immutable description.</summary>
internal sealed class GraphMutationBinding<TGraphKey> : GraphMutationBinding
    where TGraphKey : notnull
{
    private readonly GraphReferenceBinding<TGraphKey> _identity;

    internal GraphMutationBinding(
        GraphBinding hostBinding,
        GraphReferenceBinding<TGraphKey> identity,
        GraphQueryOptions? options,
        bool explicitStructural,
        bool restricted,
        DateTime? asOfUtc = null
    )
    {
        identity.Reference.EnsureValid();

        if (identity.Reference.Domain is null
            || !identity.Reference.Domain.Equals(hostBinding.ReferenceDomain))
        {
            throw new ArgumentException(
                "A mutation requires the binding's complete reference domain.",
                nameof(identity));
        }

        HostBinding = hostBinding;
        _identity = identity;
        Options = GraphQueryOptions.Resolve(options, hostBinding.QueryDefaults, hostBinding.QueryLimits);
        ExplicitStructural = explicitStructural;
        AsOfUtc = asOfUtc;
        Restricted = restricted;
    }

    internal GraphBinding HostBinding { get; }
    internal GraphReference<TGraphKey> Graph => _identity.Reference;
    internal GraphInstanceKey<TGraphKey> GraphInstance => _identity.Instance;
    internal GraphQueryOptions Options { get; }
    internal bool ExplicitStructural { get; }
    internal DateTime? AsOfUtc { get; }
    internal bool Restricted { get; }
    internal GraphModelDescriptor Descriptor => HostBinding.Descriptor;
    internal DbContext Context => HostBinding.Context;
    internal IReadOnlyList<GraphVersionState> VersionPreconditions { get; private init; } = [];

    internal GraphMutationBinding<TGraphKey> WithVersion(
        GraphVersionState version
    ) => new(HostBinding, _identity, Options, ExplicitStructural, Restricted, AsOfUtc)
    {
        VersionPreconditions = Array.AsReadOnly(
            VersionPreconditions
                .Where(current => current.Role != version.Role)
                .Append(version)

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray()),
    };

    internal GraphMutationBinding<TGraphKey> WithoutVersion() => new(
        HostBinding,
        _identity,
        Options,
        ExplicitStructural,
        Restricted,
        AsOfUtc);

    internal void RequireSameGraph(
        GraphMutationBinding<TGraphKey> other
    ) => _identity.RequireCompatible(other.Graph, nameof(other));

    internal void RequireDomainCompatible<TNodeKey>(
        GraphValue<NodeReference<TGraphKey, TNodeKey>> operand
    )
        where TNodeKey : notnull
    {
        if (operand.IsSpecified)
        {
            operand.Value.EnsureValid();
            _identity.RequireDomainCompatible(operand.Value.Graph, "reference");
        }
    }

    internal void RequireCompatible<TNodeKey>(
        GraphValue<NodeReference<TGraphKey, TNodeKey>> operand
    )
        where TNodeKey : notnull
    {
        if (operand.IsSpecified)
        {
            operand.Value.EnsureValid();
            _identity.RequireCompatible(operand.Value.Graph, "reference");
        }
    }

    /// <summary>Checks the borrowed rental; terminal entry separately checks the configured store address.</summary>
    internal void Validate() => HostBinding.Validate();

    /// <summary>Inspects complete-reference provenance and metadata without evaluating key callbacks.</summary>
    internal GraphSupport InspectReference<TNodeKey>(
        GraphValue<NodeReference<TGraphKey, TNodeKey>> operand
    )
        where TNodeKey : notnull
    {
        RequireDomainCompatible(operand);

        return operand.IsSpecified
            ? _identity.ComparisonSupport
            : GraphSupport.Supported;
    }

    /// <summary>Inspects complete-reference provenance and metadata without evaluating key callbacks.</summary>
    internal GraphSupport InspectReference<TNodeKey, TEdgeKey>(
        GraphValue<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>> operand
    )
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        RequireDomainCompatible(operand);

        return operand.IsSpecified
            ? _identity.ComparisonSupport
            : GraphSupport.Supported;
    }

    /// <summary>Validates a description's domain; terminal entry independently checks the complete instance.</summary>
    internal void RequireDomainCompatible<TNodeKey, TEdgeKey>(
        GraphValue<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>> operand
    )
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        if (operand.IsSpecified)
        {
            operand.Value.EnsureValid();
            _identity.RequireDomainCompatible(operand.Value.Graph, "reference");
        }
    }

    internal void RequireCompatible<TNodeKey, TEdgeKey>(
        GraphValue<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>> operand
    )
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        if (operand.IsSpecified)
        {
            operand.Value.EnsureValid();
            _identity.RequireCompatible(operand.Value.Graph, "reference");
        }
    }

    /// <summary>Resolves the actual provider implementation; absence is not productive support.</summary>
    internal GraphMutationExecutor? FindExecutor()
    {
        Validate();
        var extension = Context
            .GetService<IDbContextOptions>()
            .FindExtension<GraphOptionsExtension>();

        if (extension?.MutationExecutorType is null)
        {
            return null;
        }

        var services = ((IInfrastructure<IServiceProvider>)Context).Instance;

        // WHY: Validate every resolved object in the actual EF scope instead of accepting the last service.
        // Descriptor checks belong to ApplyServices; resolved objects cannot reconstruct an external container.
        return extension.ResolveMutationExecutor(
            services.GetServices<GraphMutationExecutor>(),
            Descriptor.ProviderName);
    }

    internal GraphMutationExecutor ResolveExecutor() => FindExecutor()
        ?? throw new GraphQueryException(
            GraphQueryFailureReason.MissingExecutor,
            "Register the matching native graph mutation executor before mutating graph edges.");

    /// <summary>Resolves direction only; native endpoint equality remains the provider's responsibility.</summary>
    internal EdgeKind ResolveKind<TNodeKey>(
        EdgeInput<TNodeKey> structure
    )
        where TNodeKey : notnull
    {
        ArgumentNullException.ThrowIfNull(structure);
        ArgumentNullException.ThrowIfNull(structure.Source);
        ArgumentNullException.ThrowIfNull(structure.Target);
        var kind = structure.Kind
            ?? Descriptor.Kind switch
            {
                GraphKind.Directed => EdgeKind.Directed,
                GraphKind.Undirected => EdgeKind.Undirected,
                GraphKind.Mixed => throw new ArgumentException(
                    "Mixed graphs require an explicit edge kind.",
                    nameof(structure)),

                // WHY: Mapping validation already qualified GraphKind; new kinds need explicit direction semantics.
                _ => throw new InvalidOperationException("A validated graph kind has no direction resolution."),
            };

        // WHY: This checks direction through the shared authority without claiming native endpoint equality.
        // The provider must apply the same rules again using its actual qualified self-loop fact.
        Descriptor.Rules.ValidateEdge(kind, isSelf: false);

        return kind;
    }
}

/// <summary>Preserves explicit structure and the original complete-reference operand until every terminal.</summary>
internal sealed record GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey>(
    GraphMutationBinding<TGraphKey> Binding,
    TEdgeKey Key,
    EdgeInput<TNodeKey> Structure,
    GraphValue<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>> ReferenceOperand
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Gets the edge key carrier, created once for every engine call of this request.</summary>
    internal GraphSourceKey<TEdgeKey> KeyCarrier => field ??= GraphSourceKey.Of(Key);

    /// <summary>Gets the source node key carrier, created once for every engine call of this request.</summary>
    internal GraphSourceKey<TNodeKey> SourceCarrier => field ??= GraphSourceKey.Of(Structure.Source);

    /// <summary>Gets the target node key carrier, created once for every engine call of this request.</summary>
    internal GraphSourceKey<TNodeKey> TargetCarrier => field ??= GraphSourceKey.Of(Structure.Target);
}

/// <summary>Retains an explicitly supplied typed claim, including nullable scalar null and CLR defaults.</summary>
internal sealed record GraphEdgeDataAddRequest<TGraphKey, TNodeKey, TEdgeKey, TData>(
    GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey> Operation,
    GraphData<TData> Mapping,
    TData Values
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull;

/// <summary>Retains provenance even when native removal ultimately proves the edge already absent.</summary>
internal sealed record GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey>(
    GraphMutationBinding<TGraphKey> Binding,
    TEdgeKey Key,
    GraphValue<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>> ReferenceOperand
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Gets the edge key carrier, created once for every engine call of this request.</summary>
    internal GraphSourceKey<TEdgeKey> KeyCarrier => field ??= GraphSourceKey.Of(Key);
}
