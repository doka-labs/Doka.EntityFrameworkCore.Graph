namespace Doka.Graph.Providers.Tests;

/// <summary>Checks the readiness probe that the SQL Server fixture waits for after container startup.</summary>
public sealed class SqlServerLoginWaitTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public SqlServerLoginWaitTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Each selected SQL Server profile; the readiness probe exists for this engine only.</summary>
    public static TheoryData<string> SqlServerTargets
    {
        get
        {
            var cases = new TheoryData<string>();

            foreach (var target in ProviderTarget
                .Selected()
                .Where(target => target.IsSqlServer))
            {
                cases.Add(target.Alias);
            }

            return cases;
        }
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(SqlServerTargets))]
    public async Task AcceptsLoginAsync_StartedServer_ReturnsTrue(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);

        // Act
        var accepted = await SqlServerLoginWait.AcceptsLoginAsync(database.Administration!, cancellationToken);

        // Assert
        Assert.True(accepted);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(SqlServerTargets))]
    public async Task AcceptsLoginAsync_RejectedLogin_ReturnsFalse(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        var rejected = new SqlConnectionStringBuilder(database.Administration!)
        {
            Password = "not-the-password",
        }.ConnectionString;

        // Act
        var accepted = await SqlServerLoginWait.AcceptsLoginAsync(rejected, cancellationToken);

        // Assert
        Assert.False(accepted);
    }
}
