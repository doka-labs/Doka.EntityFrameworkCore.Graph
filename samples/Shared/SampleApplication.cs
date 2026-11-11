namespace Doka.Graph.Samples;

/// <summary>Owns console cancellation and database lifetime for the executable demonstrations.</summary>
internal static class SampleApplication
{
    internal static async Task<int> RunAsync(
        string[] arguments,
        Func<SampleDatabase, CancellationToken, Task> demonstrate
    )
    {
        if (arguments is ["--help"] or ["-h"])
        {
            Console.WriteLine("Run without arguments to start a private MariaDB 12.3 container (Docker required).");
            Console.WriteLine("DOKA_GRAPH_SAMPLE_CONNECTION optionally selects an existing MariaDB server.");
            Console.WriteLine("The account must create/drop databases. Only this run's new database is removed.");

            return 0;
        }

        if (arguments.Length != 0)
        {
            // WHY: Complete the ordered exit diagnostic synchronously before returning the process status.
            // ReSharper disable once MethodHasAsyncOverload
            Console.Error.WriteLine("Unknown arguments. Use --help for execution instructions.");

            return 2;
        }

        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        using var cancellation = new SampleCancellation();
        ConsoleCancelEventHandler cancel = cancellation.Cancel;

        Console.CancelKeyPress += cancel;

        try
        {
            var database = await SampleDatabase.StartAsync(cancellation.Token);

            try
            {
                await demonstrate(database, cancellation.Token);
            }
            catch (Exception original)
            {
                try
                {
                    await database.DisposeAsync();
                }
                catch (Exception cleanup)
                {
                    throw new AggregateException("Demonstration and owned cleanup both failed.", original, cleanup);
                }

                throw;
            }

            Console.WriteLine("Demonstration completed; removing the owned sample database.");
            await database.DisposeAsync();

            return 0;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // WHY: Complete the ordered exit diagnostic synchronously before returning the process status.
            // ReSharper disable once MethodHasAsyncOverload
            Console.Error.WriteLine("Canceled; owned resources are cleaned up before exit.");

            return 130;
        }
        catch (Exception error)
        {
            // WHY: Complete the ordered exit diagnostic synchronously before returning the process status.
            // ReSharper disable once MethodHasAsyncOverload
            Console.Error.WriteLine($"{error.GetType().Name}: {error.Message}");

            // WHY: Complete the ordered exit diagnostic synchronously before returning the process status.
            // ReSharper disable once MethodHasAsyncOverload
            Console.Error.WriteLine(error.StackTrace);

            return 1;
        }
        finally
        {
            Console.CancelKeyPress -= cancel;
        }
    }
}
