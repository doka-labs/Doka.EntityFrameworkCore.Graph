namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphEntityProjectionSingleRootTests
{
    /// <summary>Checks provider-family query composition through the actual compiler without connection IO.</summary>
    /// <param name="mariaDb">Whether the compiler uses the preserved MariaDB query route.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SelectNodeEntities_NativeCompiler_KeepsOneMySqlResultRootAroundNamedHostProjectionBranches(
        bool mariaDb
    )
    {
        // Arrange
        var version = mariaDb
            ? MySqlServerVersion.MariaDb(new Version(12, 3, 3))
            : MySqlServerVersion.MySql(new Version(8, 4, 13));

        var options = new DbContextOptionsBuilder<NativeContext>()
            .UseMySql(
                "Server=localhost;Database=graph_entity_translation;User ID=unused",
                version,
                provider => provider.UseGraphs())
            .ReplaceService<IModelCacheKeyFactory, NativeModelCacheKeyFactory>()
            .AddInterceptors(new GraphReferenceTestContexts.ReferenceConnectionGuard())
            .Options;

        using var context = new NativeContext(options) { Configuration = Configure };
        var scope = context
            .Graph<ProjectionGraph>()
            .InGraph(7)
            .Structural();

        var binding = new GraphExecutionBinding<long>(scope.Binding, scope.Reference, null);
        var request = new GraphSetRequest<long, long, SimpleEdgeKey<long>>(
            binding,
            GraphSetKind.Nodes,
            [],
            null,
            false,
            true,
            [],
            [],
            [],
            []);

        var metadata = scope.Binding.Descriptor.Workset.RequireResult(scope.Binding.Descriptor);
        var raw = context
            .Set<Dictionary<string, object>>(metadata.Name)
            .FromSqlRaw("SELECT * FROM `single_entity_result_temp`")
            .AsNoTracking();

        Expression<Func<Dictionary<string, object>, long>> key = row => EF.Property<long>(row, "K0");
        var nodes = GraphQueryRelation.Create(
            raw,
            row => new NodeReference<long, long>(scope.Reference, EF.Property<long>(row, "K0")),
            [new GraphQueryOrder(key, false)]);

        // Act
        var projected = binding
            .ResolveExecutor()
            .SelectNodeEntities<long, long, SimpleEdgeKey<long>, ProjectedHost>(request, nodes);

        var ordered = projected.WithRaw(GraphQueryRelation.ApplyOrder(projected.Raw, projected.RawOrder));
        var sql = ordered.Query.ToQueryString();
        _output.WriteLine(sql);

        // Assert
        Assert.Equal(
            mariaDb
                ? 2
                : 1,
            Regex.Count(
                sql,
                "FROM `single_entity_result_temp`",
                RegexOptions.CultureInvariant));

        Assert.Contains("UNION ALL", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ProjectionFirst", sql, StringComparison.Ordinal);
        Assert.Contains("ProjectionSecond", sql, StringComparison.Ordinal);
        Assert.Contains("ORDER BY", sql, StringComparison.OrdinalIgnoreCase);

        if (!mariaDb)
        {
            Assert.Contains("LATERAL", sql, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }
}
