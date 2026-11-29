namespace Doka.Graph.Providers.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class PairGraph : GraphAccess<long, string, long>;

internal abstract class PairContext : DbContext
{
    internal static readonly string[] Keys = ["alpha", "beta", "gamma", "delta", "omega"];
    private readonly PairProbe _probe;

    protected PairContext(
        DbContextOptions options,
        PairProbe probe
    )
        : base(options)
    {
        _probe = probe;
    }

    protected abstract bool Installed { get; }

    protected override void OnConfiguring(
        DbContextOptionsBuilder optionsBuilder
    ) => optionsBuilder.AddInterceptors(_probe);

    protected override void OnModelCreating(
        ModelBuilder model
    )
    {
        var collation = IdentityNativeCollation.For(Database.ProviderName);
        model
            .Entity<PairInstance>()
            .ToTable("PairInstances")
            .HasKey(row => row.Id);

        model
            .Entity<PairInstance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var nodes = model.Entity<PairNode>();
        nodes
            .ToTable("PairNodes")
            .HasKey(row => new
            {
                row.Graph,
                row.StorageId,
            });

        nodes
            .Property(row => row.Key)
            .HasMaxLength(96)
            .UseCollation(collation);

        var edges = model.Entity<PairEdge>();
        edges
            .ToTable("PairEdges")
            .HasKey(row => new
            {
                row.Graph,
                row.Id,
            });

        edges
            .Property(row => row.From)
            .HasMaxLength(96)
            .UseCollation(collation);

        edges
            .Property(row => row.To)
            .HasMaxLength(96)
            .UseCollation(collation);

        model.HasGraph<PairGraph>(graph =>
        {
            graph
                .HasIdentity("providers.pair-worksets")
                .IsDirected()
                .IsMultigraph()
                .AllowSelfEdges();

            graph.Instances<PairInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<PairNode>(node => node
                .HasGraphKey(row => row.Graph)
                .HasNodeKey(row => row.Key));

            graph.Edges<PairEdge>(edge => edge
                .HasGraphKey(row => row.Graph)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.From)
                .HasTarget(row => row.To));

            if (Installed)
            {
                graph.UseInstalledWorksets("PairWork");
            }
        });
    }
}

internal sealed class PairTemporaryContext : PairContext
{
    public PairTemporaryContext(
        DbContextOptions options,
        PairProbe probe
    )
        : base(options, probe) { }

    protected override bool Installed => false;
}

internal sealed class PairInstalledContext : PairContext
{
    public PairInstalledContext(
        DbContextOptions options,
        PairProbe probe
    )
        : base(options, probe) { }

    protected override bool Installed => true;
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class PairInstance
{
    public long Id { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class PairNode
{
    public long Graph { get; set; }
    public long StorageId { get; set; }
    public string Key { get; set; } = string.Empty;
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class PairEdge
{
    public long Graph { get; set; }
    public long Id { get; set; }
    public string From { get; set; } = string.Empty;
    public string To { get; set; } = string.Empty;
}

/// <summary>Observes actual native private populations without adding product instrumentation.</summary>
internal sealed class PairProbe
    : DbCommandInterceptor
{
    private readonly bool _installed;
    private readonly ProviderTarget _target;

    public PairProbe(
        ProviderTarget target,
        bool installed
    )
    {
        _target = target;
        _installed = installed;
    }

    internal bool Enabled { get; set; }
    internal bool ObservedAllRoles { get; private set; }
    internal bool ObservedSeed { get; private set; }
    internal int CurrentReads { get; private set; }
    internal CancellationTokenSource? CancelAfterCurrent { get; set; }
    internal bool CanceledAfterExecution { get; private set; }

    /// <inheritdoc />
    public override async ValueTask<InterceptionResult<DbDataReader>>
        ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
    {
        if (!Enabled
            || !IsCurrent(command.CommandText))
        {
            return result;
        }

        CurrentReads++;
        var names = await NamesAsync(command.Connection!, command.Transaction, cancellationToken);
        ObservedAllRoles |= names.Count
            == (_installed
                ? 4
                : 3);

        long visited = 0;
        long current = 0;

        // WHY: Scan the indexed table-name list while separately accumulating visited and current row counts.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < names.Count; index++)
        {
            var name = names[index];

            if (name.Contains("Visited", StringComparison.Ordinal)
                || name.Contains("visited_", StringComparison.Ordinal))
            {
                visited += await CountAsync(command.Connection!, command.Transaction, name, cancellationToken);
            }
            else if (name.Contains("Current", StringComparison.Ordinal)
                || name.Contains("current_", StringComparison.Ordinal))
            {
                current += await CountAsync(command.Connection!, command.Transaction, name, cancellationToken);
            }
        }

        ObservedSeed |= visited > 0 && current > 0;

        return result;
    }

    /// <inheritdoc />
    public override ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result,
        CancellationToken cancellationToken = default
    )
    {
        if (Enabled
            && !CanceledAfterExecution
            && CancelAfterCurrent is { } cancellation
            && IsCurrent(command.CommandText))
        {
            // WHY: Cancellation follows actual native reader execution, so the probe exercises
            // workspace cleanup after creation instead of a pre-dispatch shortcut or fake reader.
            CanceledAfterExecution = true;
            cancellation.Cancel();
        }

        return ValueTask.FromResult(result);
    }

    internal async Task<long> CountRemainingAsync(
        DbConnection connection,
        DbTransaction transaction,
        CancellationToken cancellationToken
    )
    {
        var names = await NamesAsync(connection, transaction, cancellationToken);

        if (!_installed)
        {
            return names.Count;
        }

        long count = 0;

        // WHY: Sum the indexed table-name list with sequential native reads under the original transaction and token.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < names.Count; index++)
        {
            var name = names[index];

            count += await CountAsync(connection, transaction, name, cancellationToken);
        }

        return count;
    }

    private async Task<List<string>> NamesAsync(
        DbConnection connection,
        DbTransaction? transaction,
        CancellationToken cancellationToken
    )
    {
        if (_installed)
        {
            return ["PairWorkOwner", "PairWorkVisited", "PairWorkCurrent", "PairWorkNext"];
        }

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = true switch
        {
            _ when _target.IsSqlite =>
                "SELECT name FROM sqlite_temp_master WHERE type='table' AND name LIKE 'dg_pair_%'",
            _ when _target.IsPostgres => """
            SELECT relname
            FROM pg_class
            WHERE relnamespace=pg_my_temp_schema() AND relkind='r' AND relname LIKE
            'dg_pair_%'
            """,
            _ => "SELECT name FROM tempdb.sys.tables WHERE name LIKE '#dg_pair_%'",
        };

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var names = new List<string>();

        while (await reader.ReadAsync(cancellationToken))
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }

    private async Task<long> CountAsync(
        DbConnection connection,
        DbTransaction? transaction,
        string name,
        CancellationToken cancellationToken
    )
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        var quoted = _target.IsSqlServer
            ? $$"""[{{name.Replace("]", "]]", StringComparison.Ordinal)}}]"""
            : $$"""
            "{{name.Replace("\"", "\"\"", StringComparison.Ordinal)}}"
            """;

        command.CommandText = $$"""SELECT COUNT(*) FROM {{quoted}}""";

        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    private static bool IsCurrent(
        string text
    ) => text.Contains("dg_pair_current_", StringComparison.Ordinal)
        || text.Contains("dg_pair_next_", StringComparison.Ordinal)
        || text.Contains("PairWorkCurrent", StringComparison.Ordinal)
        || text.Contains("PairWorkNext", StringComparison.Ordinal);
}
