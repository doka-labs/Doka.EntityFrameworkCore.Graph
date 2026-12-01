namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriteReadBasisTests
{
    [Theory]
    [MemberData(nameof(InvalidAddresses))]
    public async Task BindAddress_IncompleteOrNullRequiredAddresses_AreRejectedBeforeNativeSourceWork(
        string target,
        string variant
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "flat", cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        var source = Source(host);
        var property = source.Metadata.FindProperty(
            variant is "partial"
                ? "Tenant"
                : "PublicId")!;

        object?[] values = variant switch
        {
            "count" => [],
            "partial" => [1L],
            _ => [null],
        };

        using var observation = database.Probe.Observe();

        // Act
        var error = Record.Exception(() =>
        {
            using var unexpected = MySqlGraphWriterSourceQuery.BindAddress(

                // WHY: Record.Exception finishes this address check and any temporary root cleanup before the frame is
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                frame,
                source,
                GraphInstanceKey.Of(s_scope),
                [property],
                values,
                MySqlGraphWriterLock.Share);
        });

        // Assert
        Assert.Equal(
            variant is "partial"
                ? GraphQueryFailureReason.UnsupportedCombination
                : GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Empty(database.Probe.Commands);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
