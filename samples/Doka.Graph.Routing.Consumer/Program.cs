namespace Doka.Graph.Routing.Consumer;

internal static class Program
{
    private static Task<int> Main(
        string[] args
    ) => SampleApplication.RunAsync(
        args,
        RoutingDemo.RunAsync,
        Console.Out,
        Console.Error,
        CancellationToken.None);
}
