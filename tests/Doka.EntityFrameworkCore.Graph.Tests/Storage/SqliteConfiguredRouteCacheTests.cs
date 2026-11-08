using Doka.EntityFrameworkCore.Graph.Sqlite;
using Microsoft.Data.Sqlite;

namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Serializes tests that temporarily change process-wide path resolution inputs.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SqliteConfiguredRouteEnvironmentIsolation
{
    /// <summary>Names the process-environment isolation boundary.</summary>
    public const string Name = "SQLite configured route environment";
}

/// <summary>Preserves SQLite route identity and dynamic path inputs after pure parsing is memoized.</summary>
[Collection(SqliteConfiguredRouteEnvironmentIsolation.Name)]
public sealed class SqliteConfiguredRouteCacheTests
{
    /// <summary>A cached DataDirectory spelling still resolves against the current Host setting.</summary>
    [Fact]
    public void DataDirectoryIsResolvedAgainForEachCapture()
    {
        var previous = AppDomain.CurrentDomain.GetData("DataDirectory");

        try
        {
            // Arrange
            using var services = new ServiceCollection()
                .AddEntityFrameworkSqlite()
                .BuildServiceProvider();

            using var connection = new SqliteConnection("Data Source=|DataDirectory|route.db");
            using var context = CreateContext(connection, services);
            var provider = new SqliteGraphReferenceProvider();
            var firstDirectory = Path.Combine(Path.GetTempPath(), "graph-route-first");
            var secondDirectory = Path.Combine(Path.GetTempPath(), "graph-route-second");
            AppDomain.CurrentDomain.SetData("DataDirectory", firstDirectory);
            var first = provider.CaptureAddress(context);

            // Act
            AppDomain.CurrentDomain.SetData("DataDirectory", secondDirectory);
            var second = provider.CaptureAddress(context);

            // Assert
            Assert.Equal(Path.GetFullPath(Path.Combine(firstDirectory, "route.db")), first.Endpoint);
            Assert.Equal(Path.GetFullPath(Path.Combine(secondDirectory, "route.db")), second.Endpoint);
            Assert.NotEqual(first, second);
            Assert.Equal("FILE", second.Transport);
        }
        finally
        {
            AppDomain.CurrentDomain.SetData("DataDirectory", previous);
        }
    }

    /// <summary>A cached relative spelling still resolves against the current working directory.</summary>
    [Fact]
    public void RelativeFilePathsAreResolvedAgainForEachCapture()
    {
        var previous = Environment.CurrentDirectory;

        try
        {
            // Arrange
            using var services = new ServiceCollection()
                .AddEntityFrameworkSqlite()
                .BuildServiceProvider();

            using var connection = new SqliteConnection("Data Source=graph-relative-route.db");
            using var context = CreateContext(connection, services);
            var provider = new SqliteGraphReferenceProvider();
            var first = provider.CaptureAddress(context);
            var nextDirectory = Path.GetFullPath(Path.GetTempPath());

            // Act
            Environment.CurrentDirectory = nextDirectory;
            var currentDirectory = Environment.CurrentDirectory;
            var second = provider.CaptureAddress(context);

            // Assert
            Assert.Equal(Path.GetFullPath(Path.Combine(previous, "graph-relative-route.db")), first.Endpoint);

            // WHY: The OS can canonicalize a directory symlink when it becomes current.
            // Resolve against that observed environment, not the spelling passed to the setter.
            Assert.Equal(Path.GetFullPath(Path.Combine(currentDirectory, "graph-relative-route.db")), second.Endpoint);
            Assert.NotEqual(previous, currentDirectory);
            Assert.NotEqual(first, second);
            Assert.Equal("FILE", second.Transport);
        }
        finally
        {
            Environment.CurrentDirectory = previous;
        }
    }

    /// <summary>
    /// Private URI replacements retain opaque identity instead of storing URI parameters in references.
    /// </summary>
    [Fact]
    public void PrivateURIReplacementUsesOpaqueConfigurationIdentity()
    {
        // Arrange
        using var services = new ServiceCollection()
            .AddEntityFrameworkSqlite()
            .BuildServiceProvider();

        using var connection = new SqliteConnection(
            "Data Source=file:private-route?mode=memory&cache=private&token=first-fixture-secret");

        using var context = CreateContext(connection, services);
        var provider = new SqliteGraphReferenceProvider();
        var first = provider.CaptureAddress(context);
        var unchanged = provider.CaptureAddress(context);

        // Act
        connection.ConnectionString =
            "Data Source=file:private-route?mode=memory&cache=private&token=second-fixture-secret";

        var replacement = provider.CaptureAddress(context);

        // Assert
        Assert.Equal(first, unchanged);
        Assert.NotEqual(first, replacement);
        Assert.Equal("CONNECTION", replacement.Transport);
        Assert.DoesNotContain("private-route", first.Endpoint, StringComparison.Ordinal);
        Assert.DoesNotContain("fixture-secret", replacement.Endpoint, StringComparison.Ordinal);
        Assert.Equal("main", replacement.Database);
    }

    /// <summary>Memoized configuration does not replace validation of the actual execution database.</summary>
    [Fact]
    public void CachedRouteDoesNotAdmitADifferentExecutionDatabase()
    {
        // Arrange
        using var services = new ServiceCollection()
            .AddEntityFrameworkSqlite()
            .BuildServiceProvider();

        using var connection = new SqliteConnection("Data Source=:memory:");
        using var context = CreateContext(connection, services);
        var provider = new SqliteGraphReferenceProvider();
        var captured = provider.CaptureAddress(context);

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => provider.ValidateExecutionAddress(captured, connection, "other"));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.SessionChanged,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);
    }

    private static DbContext CreateContext(
        SqliteConnection connection,
        IServiceProvider services
    ) => new(
        new DbContextOptionsBuilder()
            .UseSqlite(connection)
            .UseInternalServiceProvider(services)
            .Options);
}
