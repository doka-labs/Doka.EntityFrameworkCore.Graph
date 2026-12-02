namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Retains child owners on the actual EF scoped executor and its original native rental.</summary>
internal sealed partial class MySqlGraphMutationGroup
{
    private readonly List<IChild> _children = [];
    private readonly MySqlGraphMutationExecutor _executor;
    private bool _busy;
    private bool _changed;
    private bool _closed;
    private long _completed;
    private int _compositeDepth;
    private HashSet<GraphVersionState>? _consumedVersions;
    private IMySqlGraphDirectEffects? _direct;
    private GraphEffectLifetime? _effectLifetime;
    private ExceptionDispatchInfo? _failure;
    private GraphMutationBinding? _graph;
    private bool _handing;

    private MySqlGraphMutationGroup(
        MySqlGraphMutationExecutor executor,
        MySqlGraphMutationScope scope,
        bool captureDirect
    )
    {
        _executor = executor;
        Scope = scope;
        CaptureDirect = captureDirect;
    }

    internal MySqlGraphMutationScope Scope { get; }
    internal GraphExecutionScope Execution => Scope.Execution;
    internal GraphGroupReceipt Receipt => new(_completed, _changed);
    internal bool CaptureDirect { get; }

    internal GraphEffectLifetime EffectLifetime => _effectLifetime ??= new GraphEffectLifetime();
    internal IMySqlGraphHostChangePublisher? HostPublisher => _direct as IMySqlGraphHostChangePublisher;

    internal bool IsVersionConsumed(
        GraphVersionState state
    ) => _consumedVersions?.Contains(state) is true;

    internal void MarkVersionConsumed(
        GraphVersionState state
    )
    {
        if (_consumedVersions?.Contains(state) is true)
        {
            return;
        }

        Execution.Retain(1);

        try
        {
            (_consumedVersions ??= new HashSet<GraphVersionState>(ReferenceEqualityComparer.Instance)).Add(state);
        }
        catch
        {
            Execution.Release(1);

            throw;
        }
    }

    internal static MySqlGraphMutationGroup? Find(
        GraphBinding binding
    )
    {
        binding.Validate();
        var executor = ((IInfrastructure<IServiceProvider>)binding.Context)
            .Instance
            .GetServices<GraphMutationExecutor>()
            .OfType<MySqlGraphMutationExecutor>()
            .SingleOrDefault();

        var group = executor?.ActiveGroup;

        if (group is not null)
        {
            group.Scope.Lease.ValidateChildRental(binding.Rental);

            if (!ReferenceEquals(group.Scope.Lease.Context, binding.Context))
            {
                throw new InvalidOperationException("The mutation group belongs to another actual context rental.");
            }
        }

        return group;
    }

    internal static IMySqlGraphMutationUnit<T> Compose<T>(
        IMySqlGraphMutationUnit<T> unit
    ) => new Composition<T>(unit);

    internal void RequireGraph<TGraphKey>(
        GraphMutationBinding<TGraphKey> binding
    )
        where TGraphKey : notnull
    {
        Scope.Validate(CancellationToken.None);

        if (_graph is null)
        {
            _graph = binding;
        }
        else if (_graph is GraphMutationBinding<TGraphKey> original)
        {
            original.RequireSameGraph(binding);
        }
        else
        {
            throw new ArgumentException("A child operation must retain its group's complete graph identity.");
        }
    }

    internal void ThrowIfFailed() => _failure?.Throw();
}
