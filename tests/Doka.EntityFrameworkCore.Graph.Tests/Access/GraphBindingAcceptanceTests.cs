namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class GraphBindingAcceptanceTests
{
    [Fact]
    public void InGraph_DirectlyConstructedAccess_IsRejected()
    {
        // Arrange
        var access = new BasicGraph();

        // Act
        var capturedError = Record.Exception(() => access.InGraph(Guid.Empty));

        // Assert
        var error = Assert.IsType<InvalidOperationException>(capturedError);

        Assert.Contains("Graph<TAccess>", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Graph_AccessAndScope_BorrowTheSameHostAndCopiedReferenceIsPure()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var key = Guid.NewGuid();

        // Act
        var access = context.Graph<BasicGraph>();
        var scope = access.InGraph(key);
        var copied = scope.Reference;
        var borrowed = scope.Binding.Context;
        context.Dispose();
        var copiedError = Record.Exception(copied.EnsureValid);
        var disposedAccessError = Record.Exception(() => access.InGraph(key));
        var disposedScopeError = Record.Exception(() => scope.Reference);
        var disposedContextError = Record.Exception(context.Graph<BasicGraph>);

        // Assert
        Assert.Same(context, borrowed);
        Assert.Equal(key, copied.Key);
        Assert.NotEqual(new GraphReference<Guid>(key), copied);
        Assert.Null(copiedError);
        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(disposedAccessError)
                .Code);

        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(disposedScopeError)
                .Code);

        Assert.IsType<ObjectDisposedException>(disposedScopeError.InnerException);
        Assert.IsType<ObjectDisposedException>(disposedContextError);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Dispose_Pool_ReturnAndRerentalCannotReviveStaleAccessOrScope()
    {
        // Arrange
        var guard = new OfflineConnectionGuard();
        var services = new ServiceCollection();
        services.AddDbContextPool<MappingContext>(options => OfflineModelFixture.Configure(options, guard), 1);
        using var provider = services.BuildServiceProvider();
        var firstLease = provider.CreateScope();
        var first = firstLease.ServiceProvider.GetRequiredService<MappingContext>();
        var access = first.Graph<MixedGraph>();
        var scope = access.InGraph(Guid.Empty);
        var copied = scope.Reference;

        // Act
        firstLease.Dispose();
        var returnedAccessError = Record.Exception(() => access.InGraph(Guid.Empty));
        var returnedScopeError = Record.Exception(() => scope.Reference);
        using var secondLease = provider.CreateScope();
        var second = secondLease.ServiceProvider.GetRequiredService<MappingContext>();
        var staleAccessError = Record.Exception(() => access.InGraph(Guid.Empty));
        var staleScopeError = Record.Exception(() => scope.Reference);
        var fresh = second
            .Graph<MixedGraph>()
            .InGraph(Guid.Empty)
            .Reference;

        // Assert
        Assert.Same(first, second);
        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(returnedAccessError)
                .Code);

        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(returnedScopeError)
                .Code);

        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(staleAccessError)
                .Code);

        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(staleScopeError)
                .Code);

        Assert.Equal(Guid.Empty, fresh.Key);
        Assert.Equal(Guid.Empty, copied.Key);
        Assert.Equal(0, guard.OpenAttempts);
    }

    [Fact]
    public void InGraph_ActualModelsWithTheSameContextAndAccessType_HaveDistinctBindings()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var first = fixture.Create(MappingDefinitions.ConfigureBasic);
        using var second = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model
                .Entity<BasicNode>()
                .Property(row => row.Id)
                .HasColumnName("SecondNodeId");
        });

        // Act
        var firstScope = first
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty);

        var secondScope = second
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty);

        // Assert
        Assert.NotSame(first.Model, second.Model);
        Assert.NotSame(firstScope.Binding.Descriptor, secondScope.Binding.Descriptor);
        Assert.Equal(
            "Id",
            firstScope.Binding.Descriptor.Sources
                .Single(source => source.Kind == GraphSourceKind.Node)
                .Key!
                .Properties
                .Single()
                .Metadata
                .GetColumnName());

        Assert.Equal(
            "SecondNodeId",
            secondScope.Binding.Descriptor.Sources
                .Single(source => source.Kind == GraphSourceKind.Node)
                .Key!
                .Properties
                .Single()
                .Metadata
                .GetColumnName());

        Assert.Same(first, firstScope.Binding.Context);
        Assert.Same(second, secondScope.Binding.Context);
    }
}
