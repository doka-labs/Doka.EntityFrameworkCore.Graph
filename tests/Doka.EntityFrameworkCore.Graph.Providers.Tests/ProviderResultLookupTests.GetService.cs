namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderResultLookupTests
{
    /// <summary>Qualifies secondary SQL Server schema generation without claiming a native engine execution.</summary>
    [Fact]
    public void GetService_SqlServerOfflineDdlDeclares_CompleteNonuniqueLookupKeys()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<InstalledResultLookupContext<Guid>>()
            .UseSqlServer(
                "Server=unused;Database=LookupOffline;Integrated Security=true",
                native => native.UseGraphs())
            .Options;

        var probe = new ResultLookupProbe(new ProviderTarget("sqlserver-offline", null, 17), 1, true);
        using var host = new InstalledResultLookupContext<Guid>(options, probe);

        // Act
        var model = host.GetService<IDesignTimeModel>()
            .Model;

        var operations = host
            .GetService<IMigrationsModelDiffer>()
            .GetDifferences(null, model.GetRelationalModel());

        var indexes = operations
            .OfType<CreateIndexOperation>()
            .Where(index => index.Table == "LookupWorkResultVisited")
            .ToArray();

        var script = host.Database.GenerateCreateScript();

        // Assert
        Assert.Contains(
            indexes,
            index => index.Columns.SequenceEqual(new[] { "K0" })
                && index is { IsUnique: false, Filter: null });

        Assert.Equal(3, indexes.Length);
        Assert.DoesNotContain(indexes, index => index.Columns.SequenceEqual(s_expectedProviderResultLookup1));
        Assert.Contains(
            indexes,
            index => index
                    .Columns
                    .Take(4)
                    .SequenceEqual(
                        s_expectedProviderResultLookup1)
                && index is { IsUnique: false, Filter: null });

        Assert.Contains(
            indexes,
            index => index.Columns.SequenceEqual(
                    new[]
                    {
                        "S0",
                        "T0",
                        "E0",
                        "Kind",
                        "O0",
                        "K0",
                    })
                && index is { IsUnique: false, Filter: null });

        Assert.All(indexes, index => Assert.StartsWith("DokaLookup_", index.Name, StringComparison.Ordinal));
        Assert.Contains("CREATE INDEX [DokaLookup_", script, StringComparison.Ordinal);
        Assert.Contains("[K0] uniqueidentifier", script, StringComparison.Ordinal);
    }
}
