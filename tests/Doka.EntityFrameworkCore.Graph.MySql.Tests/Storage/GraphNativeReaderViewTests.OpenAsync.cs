namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeReaderViewTests
{
    private async Task<ViewRun> OpenAsync(
        string target,
        CancellationToken cancellationToken
    )
    {
        var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var context = database.CreateContext();
        var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        var frame = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            new GraphExecutionScope(new GraphQueryOptions(), cancellationToken),
            boundary,
            cancellationToken);

        var command = frame.Lease.NativeConnection.CreateCommand();
        command.Transaction = (MySqlTransaction?)frame.Lease.NativeTransaction;
        command.CommandText = Query;
        var native = await command.ExecuteReaderAsync(cancellationToken);
        var forged = new DataTable();
        forged.Columns.Add("Forged", typeof(long));
        forged.Rows.Add(999L);
        var owner = new CountingOwner(forged.CreateDataReader());
        var view = new MySqlGraphNativeReaderView(
            native,
            owner,
            new MySqlGraphCommandExecutionObservation(frame.Lease, boundary));

        return new ViewRun(
            database,
            context,
            transaction,
            frame,
            command,
            view,
            owner);
    }
}
