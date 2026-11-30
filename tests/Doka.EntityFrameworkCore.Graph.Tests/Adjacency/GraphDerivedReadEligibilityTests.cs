namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Proves source qualification from actual EF preparation without executing a query.</summary>
public sealed class GraphDerivedReadEligibilityTests
{
    [Theory]
    [InlineData("none", true)]
    [InlineData("static-host", true)]
    [InlineData("static-mapped", true)]
    [InlineData("contextual", false)]
    public async Task CanUseAsync_ActualSourceInputs_PreserveStaticAdjacencyAndDeclineContextualEligibility(
        string profile,
        bool expected
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var context = fixture.Create(
            model =>
            {
                MappingDefinitions.ConfigureBasic(model);

                if (profile == "static-host")
                {
                    model
                        .Entity<BasicNode>()
                        .HasQueryFilter(row => row.TenantId > 0);
                }

                if (profile == "static-mapped")
                {
                    model.HasGraph<BasicGraph>(graph => graph.Nodes<BasicNode>(node => node.WhereSource(row =>
                        row.Rank > 0)));
                }

                model.HasGraph<BasicGraph>(graph => graph.Adjacency(storage => storage.ToTables("InputEligibility")));
            },
            hostFilters: profile == "contextual");

        var binding = context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Maintenance()
            .Binding
            .HostBinding;

        var execution = new GraphExecutionScope(
            new GraphQueryOptions(),
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        var eligible = await GraphDerivedReadEligibility.CanUseAsync(
            binding,
            execution,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expected, eligible);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Publish_Runtime_CaptureInspectsLateInputsAndExcludesItsOwnPublicationParameter(
        bool lateInput
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var query = context
            .GetService<IQueryContextFactory>()
            .Create();

        using var capture = new GraphRelationalInputProjectionCapture(context);
        var layout = new GraphRelationalInputProjectionLayout([0], ["int"]);

        // Act
        _ = GraphRelationalInputProjectionCapture.Publish(query, layout);
        query.Parameters.Add(GraphRelationalInputProjection.PublicationParameter, true);

        if (lateInput)
        {
            query.Parameters.Add("late_native_filter_input", 1);
        }

        var actual = capture.HasRuntimeInputs;
        var published = capture.Require(1);

        // WHY: The test checks the capture after its end; the using declaration still releases it on a failure path.
        // ReSharper disable once DisposeOnUsingVariable
        capture.Dispose();

        // WHY: This negative assertion intentionally accesses the disposed capture to require ObjectDisposedException.
        // ReSharper disable once AccessToDisposedClosure
        var afterDisposal = Record.Exception(() => { _ = capture.HasRuntimeInputs; });

        // Assert
        Assert.Equal(lateInput, actual);
        Assert.Same(layout, published);
        Assert.IsType<ObjectDisposedException>(afterDisposal);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
