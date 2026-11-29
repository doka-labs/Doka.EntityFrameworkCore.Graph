namespace Doka.Graph.Samples;

/// <summary>Owns console cancellation and database lifetime for the executable demonstrations.</summary>
internal static class SampleApplication
{
    internal static async Task<int> RunAsync(
        string[] arguments,
        Func<SampleDatabase, TextWriter, CancellationToken, Task> demonstrate,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken
    )
    {
        if (ReadArguments(arguments, output, error) is { } status)
        {
            return status;
        }

        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        using var cancellation = new SampleCancellation();

        // WHY: The registration is disposed before its owner; a dispatched callback remains safe after disposal.
        await using var callerRegistration = cancellationToken.UnsafeRegister(
            static state => ((SampleCancellation)state!).Cancel(),
            cancellation);

        ConsoleCancelEventHandler cancel = cancellation.Cancel;
        Console.CancelKeyPress += cancel;

        try
        {
            return await ExecuteAsync(demonstrate, output, error, cancellation.Token);
        }
        finally
        {
            Console.CancelKeyPress -= cancel;
        }
    }

    private static int? ReadArguments(
        string[] arguments,
        TextWriter output,
        TextWriter error
    )
    {
        if (arguments is ["--help"] or ["-h"])
        {
            output.WriteLine("Run without arguments to start a private MariaDB 12.3 container (Docker required).");
            output.WriteLine("DOKA_GRAPH_SAMPLE_CONNECTION optionally selects an existing MariaDB server.");
            output.WriteLine("The account must create/drop databases. Only this run's new database is removed.");

            return 0;
        }

        if (arguments.Length != 0)
        {
            error.WriteLine("Unknown arguments. Use --help for execution instructions.");

            return 2;
        }

        return null;
    }

    private static async Task<int> ExecuteAsync(
        Func<SampleDatabase, TextWriter, CancellationToken, Task> demonstrate,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken
    )
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var database = await SampleDatabase.StartAsync(cancellationToken);
            await DemonstrateOwnedAsync(database, demonstrate, output, cancellationToken);

            return 0;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // WHY: Complete the ordered exit diagnostic synchronously before returning the process status.
            // ReSharper disable once MethodHasAsyncOverload
            error.WriteLine("Canceled; owned resources are cleaned up before exit.");

            return 130;
        }
        catch (Exception failure)
        {
            // WHY: Complete the ordered exit diagnostic synchronously before returning the process status.
            // ReSharper disable once MethodHasAsyncOverload
            error.WriteLine($"{failure.GetType().Name}: {failure.Message}");

            // WHY: Complete the ordered exit diagnostic synchronously before returning the process status.
            // ReSharper disable once MethodHasAsyncOverload
            error.WriteLine(failure.StackTrace);

            return 1;
        }
    }

    private static async Task DemonstrateOwnedAsync(
        SampleDatabase database,
        Func<SampleDatabase, TextWriter, CancellationToken, Task> demonstrate,
        TextWriter output,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await demonstrate(database, output, cancellationToken);

            // WHY: Publish the completed result before protected cleanup, without starting cancellable output work.
            // ReSharper disable once MethodHasAsyncOverload
            output.WriteLine("Demonstration completed; removing the owned sample database.");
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

        await database.DisposeAsync();
    }
}
