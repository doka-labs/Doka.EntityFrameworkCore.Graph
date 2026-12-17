namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Calls the registered <see cref="IGraphSaveCommandsInterceptor" /> instances of one context scope.</summary>
internal sealed class GraphSaveCommandsInterception
{
    private readonly DbContext _context;
    private readonly IGraphSaveCommandsInterceptor[] _interceptors;

    private GraphSaveCommandsInterception(
        DbContext context,
        IGraphSaveCommandsInterceptor[] interceptors
    )
    {
        _context = context;
        _interceptors = interceptors;
    }

    /// <summary>Finds the interceptors in the same two places as EF Core, or returns null if there is none.</summary>
    internal static GraphSaveCommandsInterception? Find(
        IServiceProvider services
    )
    {
        var injected = services.GetService<IEnumerable<IInterceptor>>() ?? [];
        var configured = services
                .GetRequiredService<IDbContextOptions>()
                .FindExtension<CoreOptionsExtension>()
                ?.Interceptors
            ?? [];

        var interceptors = injected
            .Concat(configured)
            .OfType<IGraphSaveCommandsInterceptor>()
            .Distinct(ReferenceEqualityComparer.Instance)
            .Cast<IGraphSaveCommandsInterceptor>()
            .ToArray();

        return interceptors.Length == 0
            ? null
            : new GraphSaveCommandsInterception(
                services.GetRequiredService<ICurrentDbContext>()
                    .Context,
                interceptors);
    }

    internal void SavingCommands()
    {
        foreach (var interceptor in _interceptors)
        {
            interceptor.SavingCommands(_context);
        }
    }

    internal void ExecutingBatch(
        ModificationCommandBatch batch
    )
    {
        var commands = batch.ModificationCommands;
        var entries = new List<IUpdateEntry>(commands.Count);

        // WHY: Keep ordered index access so the entries keep the actual command order of the batch.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < commands.Count; index++)
        {
            entries.AddRange(commands[index].Entries);
        }

        foreach (var interceptor in _interceptors)
        {
            interceptor.ExecutingBatch(_context, entries);
        }
    }

    /// <summary>Wraps the batches of a save that Graph does not otherwise inspect.</summary>
    internal IEnumerable<ModificationCommandBatch> Wrap(
        IEnumerable<ModificationCommandBatch> batches
    )
    {
        SavingCommands();

        foreach (var batch in batches)
        {
            ExecutingBatch(batch);

            yield return batch;
        }
    }
}
