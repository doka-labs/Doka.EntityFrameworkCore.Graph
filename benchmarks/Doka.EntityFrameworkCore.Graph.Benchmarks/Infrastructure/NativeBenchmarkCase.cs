namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

/// <summary>Shares only case ownership; actual measured operations remain in their workload slices.</summary>

// WHY: BenchmarkDotNet supplies no request token. Its callbacks select None explicitly and pass
// it through ordinary helpers; cleanup retains its independent resource lifetime.
public abstract class NativeBenchmarkCase
{
    private GraphBenchmarkDatabase? _database;

    /// <summary>Gets or sets the explicitly selected native engine; MariaDB 12.3 is the default.</summary>
    [ParamsSource(nameof(Engines))]
    public string Engine { get; set; } = "mariadb123";

    /// <summary>Gets the requested engine profiles without starting containers during discovery.</summary>
    public static IEnumerable<string> Engines => GraphBenchmarkDatabase.Engines;

    private protected GraphBenchmarkDatabase Database => _database
        ?? throw new InvalidOperationException("The benchmark case has not initialized its database.");

    /// <summary>Gets the representation selected by the actual target-specific setup.</summary>
    private protected bool IsReference { get; private set; }

    /// <summary>Initializes only the reference representation before its measured method.</summary>
    [GlobalSetup(Target = "Reference")]
    public Task SetupReferenceAsync() => SetupAsync(true, CancellationToken.None);

    /// <summary>Initializes only the selected candidate representation before its measured method.</summary>
    [GlobalSetup(Target = "Candidate")]
    public Task SetupCandidateAsync() => SetupAsync(false, CancellationToken.None);

    private async Task SetupAsync(
        bool reference,
        CancellationToken cancellationToken
    )
    {
        // WHY: Schema selection must precede model construction; each BDN method process owns
        // only its actual representation, rather than retaining an unused second server.
        IsReference = reference;
        var database = await GraphBenchmarkDatabase.OpenAsync(Engine, Configure, cancellationToken);
        _database = database;

        try
        {
            await using (var host = Database.CreateContext())
            {
                await host.Database.EnsureCreatedAsync(cancellationToken: cancellationToken);
                await SeedAsync(host, cancellationToken);
            }

            await VerifyAsync(cancellationToken);
        }
        catch (Exception primary)
        {
            _database = null;

            try
            {
                await database.DisposeAsync();
            }
            catch (Exception cleanup)
            {
                throw new AggregateException(
                    "Benchmark initialization and owned cleanup both failed.",
                    primary,
                    cleanup);
            }

            throw;
        }
    }

    /// <summary>Releases the case-owned engine after every measured operation has disposed its context.</summary>
    [GlobalCleanup]
    public async Task CleanupAsync()
    {
        if (_database is { } database)
        {
            _database = null;
            await database.DisposeAsync();
        }
    }

    private protected abstract void Configure(
        ModelBuilder model
    );

    private protected abstract Task SeedAsync(
        GraphBenchmarkContext host,
        CancellationToken cancellationToken
    );

    private protected abstract Task VerifyAsync(
        CancellationToken cancellationToken
    );

    /// <summary>Rejects invalid benchmark fixtures outside measured invocations without timing thresholds.</summary>
    private protected static async Task VerifyResultAsync(
        Func<CancellationToken, Task<long>> execute,
        long expected,
        CancellationToken cancellationToken
    )
    {
        var actual = await execute(cancellationToken);

        if (actual != expected)
        {
            throw new InvalidOperationException("The benchmark fixture did not preserve its expected semantic result.");
        }
    }

    /// <summary>Uses the common native frame for scalar workload results.</summary>
    private protected Task<long> InFrameAsync(
        Func<GraphBenchmarkContext, CancellationToken, Task<long>> operation,
        CancellationToken cancellationToken
    ) =>
        InFrameAsync<long>(operation, cancellationToken);

    /// <summary>Includes native context, Host transaction, actual operation and rollback cleanup.</summary>
    private protected async Task<TResult> InFrameAsync<TResult>(
        Func<GraphBenchmarkContext, CancellationToken, Task<TResult>> operation,
        CancellationToken cancellationToken
    )
    {
        await using var host = Database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(Database.Isolation, cancellationToken);
        var result = await operation(host, cancellationToken);

        // WHY: Releasing the measured Host frame must finish even after operation cancellation.
        await transaction.RollbackAsync(CancellationToken.None);

        return result;
    }
}

/// <summary>Seeds fixed authoritative fixture values without manufacturing derived coverage.</summary>
internal static class BenchmarkSeed
{
    internal static async Task InsertAsync(
        DbContext host,
        string table,
        (string Column, object Value)[] fields,
        CancellationToken cancellationToken
    )
    {
        var helper = host.GetService<ISqlGenerationHelper>();
        var connection = host.Database.GetDbConnection();

        if (connection.State is not ConnectionState.Open)
        {
            // WHY: The setup context owns this connection until its disposal; fixed seed inserts
            // reuse it without changing the measured operation's connection lifetime.
            await host.Database.OpenConnectionAsync(cancellationToken: cancellationToken);
        }

        await using var command = connection.CreateCommand();
        command.CommandTimeout = host.Database.GetCommandTimeout() ?? 0;
        command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
        var columns = new string[fields.Length];
        var parameters = new string[fields.Length];

        for (var index = 0; index < fields.Length; index++)
        {
            columns[index] = helper.DelimitIdentifier(fields[index].Column);
            var parameter = command.CreateParameter();
            parameter.ParameterName = "@seed" + index.ToString(CultureInfo.InvariantCulture);
            parameter.Value = fields[index].Value;
            command.Parameters.Add(parameter);
            parameters[index] = parameter.ParameterName;
        }

        // WHY: Identifier quoting and actual native parameters have separate owners; no seed
        // value enters executable SQL, including values containing quote or delimiter characters.
        command.CommandText = "INSERT INTO "
            + helper.DelimitIdentifier(table)
            + " ("
            + string.Join(",", columns)
            + ") VALUES ("
            + string.Join(",", parameters)
            + ")";

        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
