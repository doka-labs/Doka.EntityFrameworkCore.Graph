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

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                data.Add(target.Alias);
            }

            return data;
        }
    }

    /// <summary>Reports the genuine library/engine rather than inferring it from an image or NuGet version.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ObserveAsync_ActualNativeVersionAndCompatibility_MatchTheSelectedTarget(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);

        // Act
        var facts = await database.ObserveAsync(cancellationToken);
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
    public async Task ExecuteReaderAsync_SchemaCreation_InstallsTheDeclaredGraphAccessIndexes(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        var required = host
            .Model
            .GetEntityTypes()
            .SelectMany(entity => entity.GetIndexes())
            .Select(index => index.GetDatabaseName())
            .Where(name => name is not null)
            .ToHashSet(StringComparer.Ordinal);

        await host.Database.OpenConnectionAsync(cancellationToken);
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = true switch
        {
            _ when database.Target.IsSqlite => "SELECT name FROM sqlite_master WHERE type = 'index'",
            _ when database.Target.IsPostgres => "SELECT indexname FROM pg_indexes WHERE schemaname = current_schema()",
            _ => "SELECT name FROM sys.indexes WHERE name IS NOT NULL",
        };

        var installed = new HashSet<string>(StringComparer.Ordinal);

        // Act
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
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
