namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTemporalAdmissionMaskTests
{
    /// <summary>Requires the native compiler to preserve the selected provider-family admission route.</summary>
    /// <param name="mariaDb">Whether independent MariaDB predicates replace the MySQL single-source mask.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ToQueryString_NativeCompiler_PreservesTheProviderFamilyEndpointAdmissionRoute(
        bool mariaDb
    )
    {
        // Arrange
        var version = mariaDb
            ? MySqlServerVersion.MariaDb(new Version(12, 3, 3))
            : MySqlServerVersion.MySql(new Version(8, 4, 0));

        var options = new DbContextOptionsBuilder<NativeContext>()
            .UseMySql(
                "Server=localhost;Database=graph_admission_translation;User ID=unused",
                version,
                provider => provider.UseGraphs());

        using var services = NativeServiceProviderOwner.Build(options.Options);
        options.UseInternalServiceProvider(services);
        using var context = new NativeContext(options.Options);
        var query = Query(context);

        // Act
        var sql = query.ToQueryString();

        // Assert
        Assert.Equal(
            mariaDb
                ? 2
                : 1,
            Regex.Count(
                sql,
                "FROM `graph_pair_admission`",
                RegexOptions.CultureInvariant));

        Assert.Equal(
            mariaDb
                ? 0
                : 2,
            Regex.Count(
                sql,
                "MAX\\(",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));

        if (mariaDb)
        {
            Assert.Equal(
                2,
                Regex.Count(
                    sql,
                    "EXISTS\\s*\\(",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
        }

        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }
}
