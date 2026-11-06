namespace Doka.Graph.Providers.Tests;

/// <summary>Checks the actual native engine and installed indexes before claiming provider qualification.</summary>
public sealed class ProviderSchemaTests
{
    private readonly ProviderDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public ProviderSchemaTests(
        ProviderDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Gets only the native target combinations expressly selected for this execution.</summary>
    public static TheoryData<string> Targets
    {
        get
        {
            var data = new TheoryData<string>();

            foreach (var target in ProviderTarget.Selected())
            {
                data.Add(target.Alias);
            }

            return data;
        }
    }

    /// <summary>Reports the genuine library/engine rather than inferring it from an image or NuGet version.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ActualNativeVersionAndCompatibilityMatchTheSelectedTarget(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token);

        // Act
        var facts = await database.ObserveAsync(token);
        _output.WriteLine(
            "Target={0}; ActualVersion={1}; SourceId={2}; DatabaseLevel={3}; EfLevel={4}",
            target,
            facts.Version,
            facts.SourceId ?? "(not applicable)",
            facts.DatabaseLevel?.ToString(CultureInfo.InvariantCulture) ?? "(not applicable)",
            database.Target.EfLevel);

        // Assert
        Assert.Equal(database.Target.EngineMajor, facts.Major);

        if (database.Target.IsSqlite)
        {
            Assert.True(Version.Parse(facts.Version) >= new Version(3, 46, 1), facts.Version);
            Assert.False(string.IsNullOrWhiteSpace(facts.SourceId));
        }
        else if (database.Target.IsSqlServer)
        {
            Assert.Equal(database.Target.DatabaseLevel, facts.DatabaseLevel);
        }
    }

    /// <summary>Verifies mapped graph indexes in the real catalog after EF creates the native schema.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SchemaCreationInstallsTheDeclaredGraphAccessIndexes(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token);
        await using var host = database.CreateContext();
        var required = host
            .Model
            .GetEntityTypes()
            .SelectMany(entity => entity.GetIndexes())
            .Select(index => index.GetDatabaseName())
            .Where(name => name is not null)
            .ToHashSet(StringComparer.Ordinal);

        await host.Database.OpenConnectionAsync(token);
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = database.Target.IsSqlite
            ? "SELECT name FROM sqlite_master WHERE type = 'index'"
            : database.Target.IsPostgres
                ? "SELECT indexname FROM pg_indexes WHERE schemaname = current_schema()"
                : "SELECT name FROM sys.indexes WHERE name IS NOT NULL";

        var installed = new HashSet<string>(StringComparer.Ordinal);

        // Act
        await using (var reader = await command.ExecuteReaderAsync(token))
        {
            while (await reader.ReadAsync(token))
            {
                installed.Add(reader.GetString(0));
            }
        }

        // Assert
        Assert.NotEmpty(required);
        Assert.All(required, name => Assert.Contains(name!, installed));
        Assert.Empty(host.ChangeTracker.Entries());
    }
}
