namespace Doka.Graph.Providers.Tests;

/// <summary>Exercises native key composition, endpoint joins, physical continuation and comparison domains.</summary>
public sealed partial class ProviderIdentityContractTests
{
    private static readonly string[] s_expectedProviderIdentityContract1 = ["Beta", "Gamma"];
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderIdentityContractTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets native targets paired with each independently ordered physical locator representation.</summary>
    public static TheoryData<string, string> LocatorTargets
    {
        get
        {
            var data = new TheoryData<string, string>();

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                foreach (var locator in new[] { "guid", "binary", "text" })
                {
                    data.Add(target.Alias, locator);
                }
            }

            return data;
        }
    }

    private static DbContext CreateSeekContext(
        ProviderDatabase database,
        string locator,
        IdentitySeekProbe probe
    ) => locator switch
    {
        "guid" => database.CreateContext<SeekIdentityContext<Guid>>(options =>
            new SeekIdentityContext<Guid>(options, probe)),
        "binary" => database.CreateContext<SeekIdentityContext<byte[]>>(options =>
            new SeekIdentityContext<byte[]>(options, probe)),
        "text" => database.CreateContext<SeekIdentityContext<string>>(options =>
            new SeekIdentityContext<string>(options, probe)),
        _ => throw new ArgumentOutOfRangeException(nameof(locator)),
    };

    private static Task SeedSeekAsync(
        DbContext context,
        CancellationToken cancellationToken
    ) => context switch
    {
        SeekIdentityContext<Guid> host => SeedSeekAsync(host, LocatorGuid, cancellationToken),
        SeekIdentityContext<byte[]> host => SeedSeekAsync(
            host,
            index => LocatorGuid(index)
                .ToByteArray(),
            cancellationToken),
        SeekIdentityContext<string> host => SeedSeekAsync(
            host,
            index => index % 2 == 0
                ? LocatorGuid(index)
                    .ToString("N")
                    .ToUpperInvariant()
                : LocatorGuid(index)
                    .ToString("N"),
            cancellationToken),
        _ => throw new ArgumentException("An actual typed native seek context is required.", nameof(context)),
    };

    private static async Task SeedSeekAsync<TLocator>(
        SeekIdentityContext<TLocator> host,
        Func<int, TLocator> locator,
        CancellationToken cancellationToken
    )
        where TLocator : notnull
    {
        host.AddRange(
            Enumerable
                .Range(1, 162)
                .Select(value => new SeekIdentityNode { Id = value }));

        host.AddRange(
            Enumerable
                .Range(1, 160)
                .Select(value => new SeekIdentityEdge<TLocator>
                {
                    Id = value,
                    StorageId = locator(value),
                    From = 1,
                    To = value + 1,
                }));

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
    }

    private static Guid LocatorGuid(
        int index
    ) => new(
        index % 17,
        (short)(index % 11),
        (short)(index % 7),
        (byte)(index % 13),
        (byte)(index % 5),
        0,
        0,
        0,
        0,
        (byte)(index >> 8),
        (byte)index);

    private static async Task<List<string>> AliasOracleAsync(
        DbContext host,
        string input,
        CancellationToken cancellationToken
    )
    {
        var sql = host.GetService<ISqlGenerationHelper>();
        var nodes = sql.DelimitIdentifier("CollatedNodes");
        var edges = sql.DelimitIdentifier("CollatedEdges");
        var id = sql.DelimitIdentifier("Id");
        var from = sql.DelimitIdentifier("From");
        var to = sql.DelimitIdentifier("To");
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = $$"""
            SELECT n.{{id}}
            FROM {{nodes}} n
            JOIN {{edges}} e ON n.{{id}} = e.{{to}}
            WHERE e.{{from}} = @origin
            UNION SELECT n.{{id}}
            FROM {{nodes}} n
            JOIN {{edges}} b ON n.{{id}} = b.{{to}}
            JOIN {{edges}} a ON a.{{to}} = b.{{from}}
            WHERE a.{{from}} = @origin
            """;

        var parameter = command.CreateParameter();
        parameter.ParameterName = "origin";
        parameter.DbType = DbType.String;
        parameter.Value = input;
        command.Parameters.Add(parameter);
        List<string> values = [];
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }

    private static async Task<long> NativeAliasCountAsync(
        DbContext host,
        string input,
        CancellationToken cancellationToken
    )
    {
        var sql = host.GetService<ISqlGenerationHelper>();
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = $$"""
            SELECT COUNT(*)
            FROM {{sql.DelimitIdentifier("CollatedNodes")}}
            WHERE {{sql.DelimitIdentifier("Id")}} = @alias
            """;

        var parameter = command.CreateParameter();
        parameter.ParameterName = "alias";
        parameter.DbType = DbType.String;
        parameter.Value = input;
        command.Parameters.Add(parameter);

        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    private static async Task RecreateWorkspaceWithDifferentCollationAsync(
        DbContext host,
        ProviderTarget target,
        CancellationToken cancellationToken
    )
    {
        var model = host.GetService<IDesignTimeModel>()
            .Model;

        var operations = host
            .GetService<IMigrationsModelDiffer>()
            .GetDifferences(null, model.GetRelationalModel());

        const string table = "CollationWorkResultVisited";
        var create = operations
            .OfType<CreateTableOperation>()
            .Single(operation => operation.Name == table);

        var coordinate = create.Columns.Single(column => column.Name == "K0");
        coordinate.Collation = true switch
        {
            _ when target.IsSqlite => "BINARY",
            _ when target.IsPostgres => "POSIX",
            _ => "Latin1_General_100_CI_AS",
        };

        var selected = operations
            .Where(operation => operation == create
                || operation is CreateIndexOperation { Table: table })
            .ToArray();

        var generator = host.GetService<IMigrationsSqlGenerator>();
        var connection = host.GetService<IRelationalConnection>();
        var drop = generator.Generate(
            [
                new DropTableOperation
                {
                    Name = table,
                    Schema = create.Schema,
                },
            ],
            model);

        var commands = generator.Generate(selected, model);

        // WHY: Execute genuine generated migration commands through their native relational
        // owner. Rewrapping generated text as Host raw SQL loses that command provenance.
        // WHY: Execute the indexed native migration command list sequentially with its original connection and token.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < drop.Count; index++)
        {
            var command = drop[index];

            await command.ExecuteNonQueryAsync(connection, null, cancellationToken);
        }

        // WHY: Execute the indexed native migration command list sequentially with its original connection and token.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < commands.Count; index++)
        {
            var command = commands[index];

            await command.ExecuteNonQueryAsync(connection, null, cancellationToken);
        }
    }

    private sealed class CallerPredicateProbe
    {
        internal int Calls { get; private set; }

        public bool Accepts(
            string key
        )
        {
            Calls++;

            return key.Length > 0;
        }
    }
}
