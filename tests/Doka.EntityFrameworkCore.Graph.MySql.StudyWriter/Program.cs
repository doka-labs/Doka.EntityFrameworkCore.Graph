namespace Doka.EntityFrameworkCore.Graph.MySql.StudyWriter;

/// <summary>Provides a real independent-process writer for the native V18 recovery experiments.</summary>
internal static class Program
{
    private static async Task<int> Main(
        string[] args
    )
    {
        var mode = args.Length is 1
            ? args[0]
            : null;

        if (mode is not ("commit" or "lost-ack" or "crash-before-commit"))
        {
            // WHY: Complete the ordered exit diagnostic synchronously before returning the process status.
            // ReSharper disable once MethodHasAsyncOverload
            Console.Error.WriteLine("Expected one native study writer mode.");

            return 2;
        }

        var connectionString = Environment.GetEnvironmentVariable("DOKA_GRAPH_STUDY_CONNECTION");

        if (string.IsNullOrEmpty(connectionString))
        {
            // WHY: Complete the ordered exit diagnostic synchronously before returning the process status.
            // ReSharper disable once MethodHasAsyncOverload
            Console.Error.WriteLine("Missing private native study connection.");

            return 2;
        }

        try
        {
            using var deadline = GraphTestExecutionPolicy.CreateWatchdog(CancellationToken.None);
            await using var connection = new MySqlConnection(connectionString);
            await connection.OpenAsync(deadline.Token);
            await using var transaction = await connection.BeginTransactionAsync(
                IsolationLevel.RepeatableRead,
                deadline.Token);

            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandTimeout = GraphTestExecutionPolicy.CommandTimeoutSeconds;
            command.CommandText = """
            INSERT INTO NativeEdges (GraphId, FromId, ToId, TenantId, Enabled)
            VALUES (7, 1, 2, 0, 1)
            """;

            var rows = await command.ExecuteNonQueryAsync(deadline.Token);

            if (rows != 1)
            {
                throw new InvalidOperationException("Native study writer did not produce one original.");
            }

            if (mode is "crash-before-commit")
            {
                Console.WriteLine("uncommitted-ready");
                await Console.Out.FlushAsync(deadline.Token);
                await Task.Delay(Timeout.InfiniteTimeSpan, deadline.Token);

                return 3;
            }

            await transaction.CommitAsync(deadline.Token);

            // WHY: A nonzero child exit after actual commit models loss of the caller's acknowledgement.
            // The parent must establish the database outcome afresh; process failure is no commit proof.
            if (mode is "lost-ack")
            {
                return 17;
            }

            Console.WriteLine("committed-one");

            return 0;
        }
        catch (Exception error)
        {
            // WHY: Credentials arrive through the environment. Native exception messages can include
            // connection/configuration values; this process emits only a bounded failure category.
            // WHY: Complete the ordered exit diagnostic synchronously before returning the process status.
            // ReSharper disable once MethodHasAsyncOverload
            Console.Error.WriteLine(
                error is OperationCanceledException
                    ? "cancelled"
                    : "native-study-failed");

            return 3;
        }
    }
}
