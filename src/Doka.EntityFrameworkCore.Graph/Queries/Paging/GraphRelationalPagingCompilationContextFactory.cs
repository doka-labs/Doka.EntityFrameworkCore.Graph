namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Supplies a Graph postprocessor through the actual native factory's dependency record.</summary>
internal class GraphRelationalPagingCompilationContextFactory
    : IQueryCompilationContextFactory, IDisposable, IAsyncDisposable
{
    private readonly ServiceDescriptor _original;
    private readonly IServiceProvider _services;
    private IQueryCompilationContextFactory? _inner;

    // WHY: The paging services register this type by Type, and dependency injection activates it
    // only through a public constructor.
    // ReSharper disable once MemberCanBeProtected.Global
    public GraphRelationalPagingCompilationContextFactory(
        IServiceProvider services
    )
    {
        _services = services;
        _original = GraphRelationalPagingServices.OriginalCompilation(services);
        var replacements = services
            .GetRequiredService<IDbContextOptions>()
            .FindExtension<CoreOptionsExtension>()
            ?.ReplacedServices;

        // WHY: EF matches a specific replacement against the captured native type before the Graph adapter existed.
        if (replacements is not null
            && (replacements.TryGetValue(
                    (_original.ServiceType, _original.ImplementationType),
                    out var replacement)
                || replacements.TryGetValue((_original.ServiceType, null), out replacement)))
        {
            _original = ServiceDescriptor.Describe(_original.ServiceType, replacement, _original.Lifetime);
        }

        IsQualified = _original.ImplementationType is { } type
            && type.Assembly == GraphRelationalPagingServices.ResolveNativeAssembly(services)
            && type
                .GetConstructors()
                .Any(constructor => constructor
                    .GetParameters()
                    .Any(parameter => parameter.ParameterType == typeof(QueryCompilationContextDependencies)));
    }

    internal bool IsQualified { get; }

    public ValueTask DisposeAsync()
    {
        if (_inner is IAsyncDisposable disposable)
        {
            return disposable.DisposeAsync();
        }

        Dispose();

        return ValueTask.CompletedTask;
    }

    public void Dispose()
    {
        if (_inner is IDisposable disposable)
        {
            disposable.Dispose();
        }
        else if (_inner is IAsyncDisposable)
        {
            throw new InvalidOperationException("The Host compilation factory requires asynchronous disposal.");
        }
    }

    public QueryCompilationContext Create(
        bool async
    ) => Inner()
        .Create(async);

    /// <summary>Forwards the SDK's evaluation-only precompiled-query hook with its original status.</summary>
    /// <remarks>
    /// The identical diagnostic contract preserves Host behavior and experimental caller diagnostics.
    /// </remarks>
    [Experimental("EF9100")]
    public QueryCompilationContext CreatePrecompiled(
        bool async
    ) => Inner()
        .CreatePrecompiled(async);

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private IQueryCompilationContextFactory Inner()
    {
        if (_inner is not null)
        {
            return _inner;
        }

        object original;

        if (IsQualified)
        {
            var dependencies = _services.GetRequiredService<QueryCompilationContextDependencies>();
            var graphDependencies = dependencies with
            {
                QueryTranslationPostprocessorFactory = GraphRelationalPagingServices.Postprocessor(
                    _services,
                    dependencies.QueryTranslationPostprocessorFactory),
            };

            // WHY: The native factory remains authoritative; only its consumed postprocessor dependency differs.
            original = ActivatorUtilities.CreateInstance(_services, _original.ImplementationType!, graphDependencies);
        }
        else
        {
            // WHY: Unqualified compilation factories retain ordinary Host behavior; Graph terminals reject them.
            original = _original.ImplementationInstance
                ?? (_original.ImplementationType is { } type
                    ? ActivatorUtilities.CreateInstance(_services, type)
                    : _original.ImplementationFactory!(_services));
        }

        _inner = original as IQueryCompilationContextFactory
            ?? throw new InvalidOperationException("The preserved Host compilation factory is incompatible.");

        return _inner;
    }
}
