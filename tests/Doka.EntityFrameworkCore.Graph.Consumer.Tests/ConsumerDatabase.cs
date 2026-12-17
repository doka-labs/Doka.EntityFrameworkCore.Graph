namespace Doka.Graph.Consumer.Tests;

// WHY: Releasing it runs database I/O (dropping the consumer database), which this code performs only through
// asynchronous APIs; a synchronous Dispose could only block on that I/O.
/// <summary>Owns one fixture-created schema; all contexts must be disposed before its database.</summary>
internal sealed class ConsumerDatabase : IAsyncDisposable
{
    private readonly string _administration;
    private readonly string _connectionString;
    private readonly string _name;
    private readonly MySqlServerVersion _version;

    public ConsumerDatabase(
        string connectionString,
        string administration,
        string name,
        MySqlServerVersion version
    )
    {
        _connectionString = connectionString;
        _administration = administration;
        _name = name;
        _version = version;
    }

    /// <summary>Gets this case's isolated connection string without allocating another context.</summary>
    internal string ConnectionString => _connectionString;

    /// <summary>Gets the actual server version selected by the shared engine fixture.</summary>
    internal MySqlServerVersion Version => _version;

    public async ValueTask DisposeAsync()
    {
        await using var connection = new MySqlConnection(_administration);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();

        // WHY: Only the freshly created, fixture-generated name is eligible for this cleanup.
        command.CommandText = $$"""DROP DATABASE `{{_name}}`""";
        await command.ExecuteNonQueryAsync();
    }

    internal ScimGraphContext CreateContext() => CreateContext(static _ => { });

    internal ScimGraphContext CreateContext(
        Action<DbContextOptionsBuilder<ScimGraphContext>> configure
    )
    {
        var options = new DbContextOptionsBuilder<ScimGraphContext>().UseMySql(
            _connectionString,
            _version,
            provider => provider.UseGraphs());

        configure(options);

        return new ScimGraphContext(options.Options);
    }

    internal TContext CreateContext<TContext>(
        Func<DbContextOptions<TContext>, TContext> factory
    )
        where TContext : DbContext => factory(
        new DbContextOptionsBuilder<TContext>().UseMySql(_connectionString, _version, provider => provider.UseGraphs())
            .Options);
}
