namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexMappingTests
{
    /// <summary>Preserves equivalent declarations and rejects a different axis order.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GraphNodeIndexMapping_RepeatedIndexConfiguration_PreservesTheCompleteDeclaration(
        bool changeAxes
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            Configure(model, GraphNodeIndexStorage.Process);
            model.HasGraph<BasicGraph>(graph => graph.Nodes<BasicNode>(node => node.HasKdIndex(
                "spatial",
                index =>
                {
                    index
                        .UseStorage(GraphNodeIndexStorage.Process)
                        .WithVisibility(GraphNodeIndexVisibility.Fixed)
                        .Where(row => row.IsActive);

                    if (changeAxes)
                    {
                        index
                            .Axis(row => row.TenantId)
                            .Axis(row => row.Rank);
                    }
                    else
                    {
                        index
                            .Axis(row => row.Rank)
                            .Axis(row => row.TenantId);
                    }
                })));
        });

        // Act
        // WHY: Record.Exception finishes this callback before the captured context is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => context.Model);

        // Assert
        if (changeAxes)
        {
            Assert.IsType<InvalidOperationException>(failure);
        }
        else
        {
            Assert.Null(failure);
            Assert.Equal(
                2,
                GraphModelMapping.Get(context.Model, typeof(BasicGraph))
                    .NodeIndexes.Count);
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Rejects incomplete role declarations before any index operation can execute.</summary>
    [Theory]
    [InlineData("storage")]
    [InlineData("visibility")]
    [InlineData("axes")]
    [InlineData("key")]
    [InlineData("process-tables")]
    public void GraphNodeIndexMapping_IncompleteIndexContracts_FailDuringMapping(
        string missing
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph.Nodes<BasicNode>(node =>
            {
                if (missing is "key")
                {
                    node.HasOrderedIndex<long>(
                        "invalid",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Process)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed));

                    return;
                }

                node.HasKdIndex(
                    "invalid",
                    index =>
                    {
                        if (missing is not "storage")
                        {
                            index.UseStorage(GraphNodeIndexStorage.Process);
                        }

                        if (missing is not "visibility")
                        {
                            index.WithVisibility(GraphNodeIndexVisibility.Fixed);
                        }

                        if (missing is not "axes")
                        {
                            index.Axis(row => row.Rank);
                        }

                        if (missing is "process-tables")
                        {
                            index.ToTables("InvalidIndex", null);
                        }
                    });
            }));
        });

        // Act
        // WHY: Record.Exception finishes this callback before the captured context is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => context.Model);

        // Assert
        Assert.IsType<GraphMappingException>(failure);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
