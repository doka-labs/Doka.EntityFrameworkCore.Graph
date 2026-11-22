namespace Doka.Graph.FamilyTree.Consumer;

internal static class Program
{
    private static Task<int> Main(
        string[] args
    ) => SampleApplication.RunAsync(
        args,
        FamilyTreeDemo.RunAsync,
        Console.Out,
        Console.Error,
        CancellationToken.None);
}
