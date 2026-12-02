namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeFaultOriginTests
{
    /// <summary>Does not infer native execution from a suppressed command whose executed callback throws.</summary>
    [Theory]
    [MemberData(nameof(DriverProfiles))]
    public async Task ExecuteTargetAsync_SuppressionAndAFailingExecutedCallback_SupplyNoNativeOrigin(
        string target,
        bool asynchronous
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        var oldFailure = await OldAbortAsync(database, cancellationToken);
        var callback = new SuppressedFailure(oldFailure);
        await using var context = database.CreateContext(interceptor: callback);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            boundary,
            cancellationToken);

        await ProtectAsync(scope, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => ExecuteTargetAsync(
            scope,
            execution,
            asynchronous,
            cancellationToken,
            SuppressedSql));

        var primary = failure ?? throw new InvalidOperationException("The suppressed callback unexpectedly succeeded.");
        await scope.CompensateAsync(primary, CancellationToken.None);

        // WHY: The Act phase deliberately closes scope before var value = await ScalarAsync(context, "SELECT `Value`
        // FROM `OriginRows` WHERE `Id` = 1", cancellationToken); and the subsequent native-state/cleanup assertions;
        // the using declaration remains a failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var value = await ScalarAsync(context, "SELECT `Value` FROM `OriginRows` WHERE `Id` = 1", cancellationToken);

        // Assert
        Assert.Same(oldFailure, primary);
        Assert.True(callback.Suppressed);
        Assert.True(callback.Executed);
        Assert.Null(boundary.NativeCommandFailure);
        Assert.Equal(1, value);
        Assert.True(boundary.FinalTransactionActive);
        Assert.True(boundary.GatesReleased);
    }
}
