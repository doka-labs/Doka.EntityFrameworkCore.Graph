namespace Doka.Graph.Indexes.Consumer;

internal static class Program
{
    private static Task<int> Main(
        string[] args
    ) => SampleApplication.RunAsync(
        args,
        IndexDemo.RunAsync,
        Console.Out,
        Console.Error,
        CancellationToken.None);
}
