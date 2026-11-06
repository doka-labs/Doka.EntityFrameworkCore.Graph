namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class GraphMutationCompilationTests
{
    private const string Imports = """
                                   using System;
                                   using System.Threading;
                                   using System.Threading.Tasks;
                                   using Doka.Graph;
                                   using Doka.EntityFrameworkCore.Graph;
                                   using Doka.EntityFrameworkCore.Graph.Tests;
                                   """;

    private const string Positive = """
                                    public static class MutationPositiveControl
                                    {
                                        public static async Task TypedCalls(
                                            GraphScope<Guid, long, SimpleEdgeKey<long>> simple,
                                            GraphScope<ScopeKey, ResourceKey, MembershipId> multi,
                                            GraphData<string?> note,
                                            CancellationToken cancellationToken)
                                        {
                                            GraphMutationWriter<Guid, long, SimpleEdgeKey<long>> writer = simple.Mutations();
                                            EdgeInput<long> structure = new(1, 2);
                                            GraphEdgeAddReceipt<Guid, long, SimpleEdgeKey<long>> added =
                                                await writer.AddEdgeAsync(structure, cancellationToken);
                                            GraphEdgeRemoveReceipt<Guid, long, SimpleEdgeKey<long>> removed =
                                                await writer.Edge(added.Edge).RemoveAsync(cancellationToken);
                                            GraphEdgeDataMutation<Guid, long, SimpleEdgeKey<long>, string?> data =
                                                writer.Edge(removed.Key).WithData(note);
                                            await data.EnsureAsync(structure, null, cancellationToken);
                                            await writer.Edge(removed.Key).ReplaceWithAsync(structure, cancellationToken);
                                            await writer.Edge(removed.Key).ReplaceWithAsync(structure, cancellationToken);
                                            await data.ReplaceWithAsync(structure, null, cancellationToken);
                                            await data.ReplaceWithAsync(structure, null, cancellationToken);
                                            await writer.WithData(note).AddEdgeAsync(structure, null, cancellationToken);
                                            await simple.AddEdgeAsync(1, 2, cancellationToken);
                                            await simple.RemoveEdgeAsync(1, 2, cancellationToken);
                                            GraphMutationWriter<ScopeKey, ResourceKey, MembershipId> independent = multi.Mutations();
                                            EdgeInput<ResourceKey> relation = new(new ResourceKey(0, 1), new ResourceKey(1, 2));
                                            GraphEdgeAddReceipt<ScopeKey, ResourceKey, MembershipId> named =
                                                await independent.AddNamedEdgeAsync(default, relation, cancellationToken);
                                            await independent.WithData(note).AddNamedEdgeAsync(default, relation, null, cancellationToken);
                                            await independent.Edge(named.Edge).WithData(note).EnsureAsync(relation, null, cancellationToken);
                                            _ = independent.InspectSupport(GraphMutationOperation.EnsureEdge);
                                            _ = independent.Edge(named.Edge).InspectSupport(GraphEdgeMutationOperation.Remove);
                                            _ = data.InspectSupport(GraphEdgeMutationOperation.Ensure);
                                        }
                                    }
                                    """;

    private readonly ITestOutputHelper _output;

    public GraphMutationCompilationTests(
        ITestOutputHelper output
    )
    {
        _output = output;
    }

    [Theory]
    [InlineData("graph-key", "CS1503")]
    [InlineData("node-key", "CS1503")]
    [InlineData("edge-key", "CS1503")]
    [InlineData("payload", "CS1503")]
    [InlineData("anonymous-multi", "CS1503")]
    [InlineData("add-receipt", "CS0029")]
    [InlineData("remove-receipt", "CS0029")]
    public async Task TypedPublicMutationControlPrecedesEachExactNegativeDiagnostic(
        string variant,
        string expectedCode
    )
    {
        // Arrange
        using var compiler = new GraphCompilerDriver();
        var positive = await compiler.CompileAsync(
            new Dictionary<string, string>
            {
                ["Positive.cs"] = Imports + Environment.NewLine + Positive,
            },
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var source = Imports + Environment.NewLine + Negative(variant);

        // Act
        var negative = await compiler.CompileAsync(
            new Dictionary<string, string>
            {
                ["Negative.cs"] = source,
            },
            [positive.AssemblyPath],
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        _output.WriteLine("Positive control: exit=" + positive.ExitCode + Environment.NewLine + positive.Output);
        _output.WriteLine(
            variant
            + ": exit="
            + negative.ExitCode
            + "; expected="
            + expectedCode
            + "; actual="
            + string.Join(",", negative.DiagnosticCodes)
            + Environment.NewLine
            + negative.Output);

        // Assert
        Assert.True(positive.ExitCode == 0, positive.Output);
        Assert.Empty(positive.DiagnosticCodes);
        Assert.True(negative.ExitCode != 0, variant + " unexpectedly compiled.");
        Assert.Equal(new[] { expectedCode }, negative.DiagnosticCodes);
    }

    private static string Negative(
        string variant
    ) => variant switch
    {
        "graph-key" => """
                       public static class WrongGraphKey
                       {
                           public static object Bind(MappingContext context)
                               => context.Graph<ScimGraph>().InGraph(Guid.Empty).Mutations();
                       }
                       """,
        "node-key" => """
                      public static class WrongNodeKey
                      {
                          public static Task Run(GraphMutationWriter<Guid, long, SimpleEdgeKey<long>> writer,
                              CancellationToken token)
                              => GraphMutationExtensions.AddEdgeAsync<Guid, long>(writer,
                                  new EdgeInput<string>("first", "second"), token);
                      }
                      """,
        "edge-key" => """
                      public static class WrongEdgeKey
                      {
                          public static object Bind(GraphMutationWriter<ScopeKey, ResourceKey, MembershipId> writer)
                              => writer.Edge(Guid.Empty);
                      }
                      """,
        "payload" => """
                     public static class WrongPayload
                     {
                         public static Task Run(
                             GraphEdgeDataMutation<Guid, long, SimpleEdgeKey<long>, string?> mutation,
                             CancellationToken token)
                             => mutation.EnsureAsync(new EdgeInput<long>(1, 2), 42, token);
                     }
                     """,
        "anonymous-multi" => """
                             public static class AnonymousMultigraph
                             {
                                 public static Task Run(GraphMutationWriter<ScopeKey, ResourceKey, MembershipId> writer,
                                     CancellationToken token)
                                     => GraphMutationExtensions.AddEdgeAsync<ScopeKey, ResourceKey>(writer,
                                         new EdgeInput<ResourceKey>(new ResourceKey(0, 1), new ResourceKey(1, 2)), token);
                             }
                             """,
        "add-receipt" => """
                         public static class WrongAddReceipt
                         {
                             public static Task<GraphEdgeAddReceipt<ScopeKey, ResourceKey, Guid>> Run(
                                 GraphMutationWriter<ScopeKey, ResourceKey, MembershipId> writer,
                                 CancellationToken token)
                                 => writer.AddNamedEdgeAsync(default,
                                     new EdgeInput<ResourceKey>(new ResourceKey(0, 1), new ResourceKey(1, 2)), token);
                         }
                         """,
        "remove-receipt" => """
                            public static class WrongRemoveReceipt
                            {
                                public static Task<GraphEdgeRemoveReceipt<ScopeKey, ResourceKey, Guid>> Run(
                                    GraphEdgeMutation<ScopeKey, ResourceKey, MembershipId> mutation,
                                    CancellationToken token)
                                    => mutation.RemoveAsync(token);
                            }
                            """,
        _ => throw new ArgumentOutOfRangeException(nameof(variant)),
    };
}
