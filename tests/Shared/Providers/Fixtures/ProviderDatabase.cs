namespace Doka.Graph.Providers.Tests;

// WHY: Releasing it runs database I/O (dropping the provider database), which this code performs only through
// asynchronous APIs; a synchronous Dispose could only block on that I/O.
/// <summary>Owns only a freshly claimed database or SQLite anchor and never adopts a preexisting store.</summary>
internal sealed class ProviderDatabase : IAsyncDisposable
{
    private readonly string? _administration;
    private readonly SqliteConnection? _anchor;
    private readonly string _connectionString;
    private readonly string? _directory;
    private int _disposed;

    private ProviderDatabase(
        ProviderTarget target,
        string name,
        string connectionString,
        string? administration = null,
        SqliteConnection? anchor = null,
        string? directory = null
    )
    {
        Target = target;
        Name = name;
        _connectionString = connectionString;
        _administration = administration;
        _anchor = anchor;
        _directory = directory;
    }

    internal ProviderTarget Target { get; }
    internal string Name { get; }

    /// <summary>The administrator connection string of the server that holds this database, if it has one.</summary>
    internal string? Administration => _administration;

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        if (_anchor is not null)
        {
            await _anchor.DisposeAsync();

            if (_directory is not null)
            {
                Directory.Delete(_directory, true);
            }

            return;
        }

        await using var connection = OpenConnection(Target, _administration!);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();

        // WHY: Names are fixture-generated ownership claims; arbitrary configured database names never enter cleanup.
        command.CommandText = Target.IsPostgres
            ? $$"""DROP DATABASE "{{Name}}" WITH (FORCE)"""
            : $$"""
            ALTER DATABASE [{{Name}}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
            DROP DATABASE [{{Name}}]
            """;

        await command.ExecuteNonQueryAsync();
    }

    internal ProviderContext CreateContext(
        Action<GraphOptionsBuilder>? graphOptions = null,
        DbConnection? sharedConnection = null
    ) => CreateContext<ProviderContext>(options => new ProviderContext(options), graphOptions, sharedConnection);

    internal TContext CreateContext<TContext>(
        [InstantHandle] Func<DbContextOptions<TContext>, TContext> factory,
        Action<GraphOptionsBuilder>? graphOptions = null,
        DbConnection? sharedConnection = null
    )
        where TContext : DbContext
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var options = new DbContextOptionsBuilder<TContext>();

        if (Target.IsSqlite)
        {
            if (sharedConnection is null)
            {
                options.UseSqlite(_connectionString, ConfigureSqlite);
            }
            else
            {
                options.UseSqlite(sharedConnection, ConfigureSqlite);
            }
        }
        else if (Target.IsPostgres)
        {
            if (sharedConnection is null)
            {
                options.UseNpgsql(_connectionString, ConfigurePostgres);
            }
            else
            {
                options.UseNpgsql(sharedConnection, ConfigurePostgres);
            }
        }
        else
        {
            if (sharedConnection is null)
            {
                options.UseSqlServer(_connectionString, ConfigureSqlServer);
            }
            else
            {
                options.UseSqlServer(sharedConnection, ConfigureSqlServer);
            }
        }

        return factory(options.Options);

        void ConfigureSqlite(
            SqliteDbContextOptionsBuilder native
        )
        {
            native.CommandTimeout(GraphTestExecutionPolicy.CommandTimeoutSeconds);

            if (graphOptions is null)
            {
                native.UseGraphs();
            }
            else
            {
                native.UseGraphs(graphOptions);
            }
        }

        void ConfigurePostgres(
            NpgsqlDbContextOptionsBuilder native
        )
        {
            native.CommandTimeout(GraphTestExecutionPolicy.CommandTimeoutSeconds);
            native.SetPostgresVersion(Target.EngineMajor, 0);

            if (graphOptions is null)
            {
                native.UseGraphs();
            }
            else
            {
                native.UseGraphs(graphOptions);
            }
        }

        void ConfigureSqlServer(
            SqlServerDbContextOptionsBuilder native
        )
        {
            native.CommandTimeout(GraphTestExecutionPolicy.CommandTimeoutSeconds);
            native.UseCompatibilityLevel(Target.EfLevel);

            if (graphOptions is null)
            {
                native.UseGraphs();
            }
            else
            {
                native.UseGraphs(graphOptions);
            }
        }
    }

    internal static async Task<ProviderDatabase> CreateSqliteAsync(
        ProviderTarget target,
        string name,
        CancellationToken cancellationToken
    )
    {
        string? directory = null;
        var settings = new SqliteConnectionStringBuilder
        {
            Pooling = false,
            DefaultTimeout = GraphTestExecutionPolicy.CommandTimeoutSeconds,
        };

        if (target.Alias == "sqlite-memory")
        {
            settings.DataSource = name;
            settings.Mode = SqliteOpenMode.Memory;
            settings.Cache = SqliteCacheMode.Shared;
        }
        else
        {
            directory = Directory.CreateTempSubdirectory("dg-provider-")
                .FullName;

            settings.DataSource = Path.Combine(directory, name + ".db");
        }

        var anchor = new SqliteConnection(settings.ConnectionString);

        try
        {
            // WHY: The anchor owns an in-memory database across independent EF context connections.
            // File databases use the same lifetime so both configurations exercise identical disposal.
            await anchor.OpenAsync(cancellationToken);

            return new ProviderDatabase(target, name, settings.ConnectionString, anchor: anchor, directory: directory);
        }
        catch (Exception primary)
        {
            try
            {
                await anchor.DisposeAsync();

                if (directory is not null)
                {
                    Directory.Delete(directory, true);
                }
            }
            catch (Exception cleanup)
            {
                throw new AggregateException(primary, cleanup);
            }

            throw;
        }
    }

    internal static async Task<ProviderDatabase> CreateServerAsync(
        ProviderTarget target,
        ProviderServer server,
        string name,
        CancellationToken cancellationToken
    )
    {
        await using var connection = OpenConnection(target, server.Administration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = target.IsPostgres
            ? $$"""
            CREATE DATABASE "{{name}}"
            """
            : $$"""CREATE DATABASE [{{name}}]""";

        await command.ExecuteNonQueryAsync(cancellationToken);
        var connectionString = target.IsPostgres
            ? new NpgsqlConnectionStringBuilder(server.Administration) { Database = name }.ConnectionString
            : new SqlConnectionStringBuilder(server.Administration) { InitialCatalog = name }.ConnectionString;

        var database = new ProviderDatabase(target, name, connectionString, server.Administration);

        try
        {
            if (target.IsSqlServer)
            {
                command.CommandText = $$"""
                    ALTER DATABASE [{{name}}]
                    SET COMPATIBILITY_LEVEL = {{target.DatabaseLevel.ToString(CultureInfo.InvariantCulture)}};
                    ALTER DATABASE [{{name}}]
                    SET ALLOW_SNAPSHOT_ISOLATION ON
                    """;

                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            return database;
        }
        catch (Exception primary)
        {
            try
            {
                await database.DisposeAsync();
            }
            catch (Exception cleanup)
            {
                throw new AggregateException(primary, cleanup);
            }

            throw;
        }
    }

    internal async Task<ProviderNativeFacts> ObserveAsync(
        CancellationToken cancellationToken
    )
    {
        await using var context = CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = true switch
        {
            _ when Target.IsSqlite => "SELECT sqlite_version(), sqlite_source_id()",
            _ when Target.IsPostgres => "SELECT version(), current_setting('server_version_num')",
            _ => """
                SELECT CONVERT(nvarchar(128), SERVERPROPERTY('ProductVersion')),
                compatibility_level
                FROM sys.databases
                WHERE name = DB_NAME()
                """,
        };

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("The actual native version query returned no row.");
        }

        var version = reader.GetString(0);
        var second = Convert.ToString(reader.GetValue(1), CultureInfo.InvariantCulture)!;
        var major = true switch
        {
            _ when Target.IsSqlite => Version.Parse(version)
                .Major,
            _ when Target.IsPostgres => int.Parse(second, CultureInfo.InvariantCulture) / 10000,
            _ => Version.Parse(version)
                .Major,
        };

        return new ProviderNativeFacts(
            version,
            major,
            Target.IsSqlite
                ? second
                : null,
            Target.IsSqlServer
                ? int.Parse(second, CultureInfo.InvariantCulture)
                : null);
    }

    private static DbConnection OpenConnection(
        ProviderTarget target,
        string connectionString
    ) => target.IsPostgres
        ? new NpgsqlConnection(connectionString)
        : new SqlConnection(connectionString);
}
