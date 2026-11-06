namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks explicit cancellation and unambiguous typed calls against the actual public assemblies.</summary>
public sealed class GraphRequiredCancellationCompilationTests
{
    private const string Imports = """
                                   using System;
                                   using System.Collections.Generic;
                                   using System.Linq.Expressions;
                                   using System.Threading;
                                   using Doka.Graph;
                                   using Doka.EntityFrameworkCore.Graph;
                                   """;

    private const string Positive = """
                                    public sealed class DependencyRow
                                    {
                                        public long Domain { get; set; }
                                    }

                                    public static class ExplicitCalls
                                    {
                                        public static void ValuesAndEquality(DateTimeOffset instant)
                                        {
                                            GraphValue<string?> omitted = GraphValue.Omitted<string?>();
                                            GraphValue<string?> suppliedNull = GraphValue.Specified<string?>(null);
                                            IEqualityComparer<GraphReference<string>> graphs =
                                                GraphReference.CreateComparer(EqualityComparer<string>.Default);

                                            IEqualityComparer<NodeReference<string, string>> nodes =
                                                NodeReference.CreateComparer<string, string>(
                                                    StringComparer.OrdinalIgnoreCase, StringComparer.Ordinal);

                                            IEqualityComparer<EdgeReference<string, long, string>> edges =
                                                EdgeReference.CreateComparer<string, long, string>(StringComparer.Ordinal, StringComparer.Ordinal);

                                            IEqualityComparer<SimpleEdgeKey<string>> simple =
                                                SimpleEdgeKey.CreateComparer<string>(StringComparer.OrdinalIgnoreCase);

                                            _ = GraphTimePolicy.ToUtc(instant);
                                        }

                                        public static void Maintenance(
                                            GraphMaintenance<long, long, SimpleEdgeKey<long>> maintenance,
                                            GraphValidationOptions options,
                                            CancellationToken token)
                                        {
                                            _ = maintenance.ValidateAsync(token);
                                            _ = maintenance.ValidateAsync(options, token);
                                            _ = maintenance.PlanRebuildAsync(token);
                                            _ = maintenance.PlanRebuildAsync(GraphRebuildMode.Online, token);
                                            _ = maintenance.RebuildAsync(CancellationToken.None);
                                        }

                                        public static void Dependencies(GraphHostReadProofBuilder<long> proof)
                                        {
                                            Expression<Func<DependencyRow, long>> domain = row => row.Domain;
                                            var shape = GraphKey.Components((long key) => key, (long part) => part);
                                            _ = proof.FixedDependency<DependencyRow>();
                                            _ = proof.FixedDependency<DependencyRow>(entityTypeName: "Shared.Dependency");
                                            _ = proof.Dependency(domain);
                                            _ = proof.Dependency(domain, entityTypeName: "Shared.Dependency");
                                            _ = proof.DependencyComponents(shape, domain);
                                            _ = proof.DependencyComponents(shape, domain, entityTypeName: "Shared.Dependency");
                                        }

                                        public static void Durations(
                                            GraphEdgeDurationMutation<long, long, SimpleEdgeKey<long>> duration,
                                            GraphDurationProfile profile,
                                            CancellationToken token)
                                        {
                                            _ = duration.ReplaceAsync(default, token);
                                            _ = duration.ReplaceAsync(duration: TimeSpan.Zero, cancellationToken: token);
                                            _ = duration.ReplaceProfileAsync(profile, token);
                                            _ = duration.ReplaceProfileAsync(profile: profile, cancellationToken: token);
                                        }

                                        public static void Mutations(
                                            GraphScope<long, long, SimpleEdgeKey<long>> scope,
                                            GraphMutationWriter<long, long, SimpleEdgeKey<long>> writer,
                                            GraphEdgeDataWriter<long, long, SimpleEdgeKey<long>, string> data,
                                            GraphEdgeMutation<long, long, SimpleEdgeKey<long>> edge,
                                            GraphEdgeDataMutation<long, long, SimpleEdgeKey<long>, string> edgeData,
                                            GraphData<string> mapping,
                                            CancellationToken token)
                                        {
                                            EdgeInput<long> structure = new(1, 2);
                                            _ = writer.AddEdgeAsync(structure, token);
                                            _ = writer.AddEdgeAsync(1L, 2L, token);
                                            _ = data.AddEdgeAsync(structure, "value", token);
                                            _ = scope.AddEdgeAsync(1L, 2L, token);
                                            _ = edge.ReplaceWithAsync(structure, token);
                                            _ = edgeData.ReplaceWithAsync(structure, "value", token);
                                            _ = writer.AddNodeAsync(1L, token);
                                            _ = writer.AddNodeAsync(1L, mapping, "value", token);
                                        }

                                        public static void Queries(
                                            GraphReachabilityQuery reachability,
                                            GraphCostQuery<long, long, SimpleEdgeKey<long>, long> costs,
                                            GraphJourneyQuery<long, long, SimpleEdgeKey<long>> journey,
                                            GraphQuery<long> nodes,
                                            CancellationToken token)
                                        {
                                            _ = reachability.ExecuteAsync(token);
                                            _ = reachability.ExploreAsync(CancellationToken.None);
                                            _ = costs.MinimumAsync(token);
                                            _ = journey.EarliestArrivalAsync(token);
                                            _ = nodes.ToListAsync(token);
                                            _ = nodes.AsAsyncEnumerable(token);
                                        }
                                    }
                                    """;

    private readonly ITestOutputHelper _output;

    public GraphRequiredCancellationCompilationTests(
        ITestOutputHelper output
    )
    {
        _output = output;
    }

    /// <summary>Accepts explicit owned tokens and an explicitly uncancelable operation across API families.</summary>
    [Fact]
    public async Task ExplicitCancellationAndTypedOperationChoicesCompile()
    {
        // Arrange
        using var compiler = new GraphCompilerDriver();
        var source = Imports + Environment.NewLine + Positive;

        // Act
        var result = await compiler.CompileAsync(
            new Dictionary<string, string> { ["Explicit.cs"] = source },
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        _output.WriteLine(result.Output);
        Assert.Equal(0, result.ExitCode);
        Assert.Empty(result.DiagnosticCodes);
        Assert.DoesNotContain(": warning ", result.Output, StringComparison.Ordinal);
    }

    /// <summary>Rejects omitted cancellation at real query, mutation, maintenance and streaming boundaries.</summary>
    [Fact]
    public async Task OmittedCancellationFailsForEachPublicOperationFamily()
    {
        // Arrange
        using var compiler = new GraphCompilerDriver();
        var cases = new (string Name, string Parameters, string Call)[]
        {
            ("Validation", "GraphMaintenance<long, long, SimpleEdgeKey<long>> value", "value.ValidateAsync()"),
            ("RebuildPlan", "GraphMaintenance<long, long, SimpleEdgeKey<long>> value", "value.PlanRebuildAsync()"),
            ("Rebuild", "GraphMaintenance<long, long, SimpleEdgeKey<long>> value", "value.RebuildAsync()"),
            ("Duration", "GraphEdgeDurationMutation<long, long, SimpleEdgeKey<long>> value",
                "value.ReplaceAsync(TimeSpan.Zero)"),
            ("Profile",
                "GraphEdgeDurationMutation<long, long, SimpleEdgeKey<long>> value, GraphDurationProfile profile",
                "value.ReplaceProfileAsync(profile)"),
            ("Node", "GraphMutationWriter<long, long, SimpleEdgeKey<long>> value", "value.AddNodeAsync(1L)"),
            ("Edge", "GraphMutationWriter<long, long, SimpleEdgeKey<long>> value",
                "value.AddEdgeAsync(new EdgeInput<long>(1, 2))"),
            ("Reachability", "GraphReachabilityQuery value", "value.ExecuteAsync()"),
            ("Cost", "GraphCostQuery<long, long, SimpleEdgeKey<long>, long> value", "value.MinimumAsync()"),
            ("Journey", "GraphJourneyQuery<long, long, SimpleEdgeKey<long>> value", "value.EarliestArrivalAsync()"),
            ("Set", "GraphQuery<long> value", "value.ToListAsync()"),
            ("Stream", "GraphQuery<long> value", "value.AsAsyncEnumerable()"),
        };

        var sources = new Dictionary<string, string>();

        for (var index = 0; index < cases.Length; index++)
        {
            var item = cases[index];
            sources.Add(
                item.Name + ".cs",
                Imports
                + Environment.NewLine
                + "public static class Missing"
                + item.Name
                + " { public static void Run("
                + item.Parameters
                + ") => _ = "
                + item.Call
                + "; }");
        }

        // Act
        var result = await compiler.CompileAsync(
            sources,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        _output.WriteLine(result.Output);
        Assert.NotEqual(0, result.ExitCode);
        Assert.Collection(
            result.DiagnosticCodes,
            static code => Assert.Equal("CS1501", code),
            static code => Assert.Equal("CS7036", code));

        for (var index = 0; index < cases.Length; index++)
        {
            Assert.Contains("_" + cases[index].Name + ".cs(", result.Output, StringComparison.Ordinal);
        }
    }

    /// <summary>Guards public constructors and methods against implicit or nonfinal cancellation parameters.</summary>
    [Fact]
    public void EveryDeclaredPublicCancellationParameterIsRequired()
    {
        // Arrange
        var assemblies = new[] { typeof(GraphAccess).Assembly, typeof(GraphValue<>).Assembly };
        var checkedMembers = new List<string>();

        // Act
        var violations = CancellationDefaults(assemblies, checkedMembers);

        // Assert
        Assert.NotEmpty(checkedMembers);
        _output.WriteLine(string.Join(Environment.NewLine, violations));
        Assert.Empty(violations);
    }

    private static List<string> CancellationDefaults(
        Assembly[] assemblies,
        List<string> checkedMembers
    )
    {
        var violations = new List<string>();

        for (var assemblyIndex = 0; assemblyIndex < assemblies.Length; assemblyIndex++)
        {
            var types = assemblies[assemblyIndex]
                .GetExportedTypes();

            for (var typeIndex = 0; typeIndex < types.Length; typeIndex++)
            {
                var type = types[typeIndex];
                var methods = type.GetMethods(
                    BindingFlags.Public
                    | BindingFlags.Static
                    | BindingFlags.Instance
                    | BindingFlags.DeclaredOnly);

                var constructors = type.GetConstructors();

                for (var index = 0; index < methods.Length; index++)
                {
                    CheckCancellation(methods[index], checkedMembers, violations);
                }

                for (var index = 0; index < constructors.Length; index++)
                {
                    CheckCancellation(constructors[index], checkedMembers, violations);
                }
            }
        }

        return violations;
    }

    private static void CheckCancellation(
        MethodBase member,
        List<string> checkedMembers,
        List<string> violations
    )
    {
        var parameters = member.GetParameters();

        for (var index = 0; index < parameters.Length; index++)
        {
            var parameter = parameters[index];

            if (parameter.ParameterType != typeof(CancellationToken))
            {
                continue;
            }

            var name = member.DeclaringType!.FullName + "." + member.Name + ": " + parameter.Name;
            checkedMembers.Add(name);

            // WHY: The compiler appends callback/state to delegate BeginInvoke. The declared Invoke
            // still checks token position; both methods must retain a required token without a default.
            var generatedDelegateStart = member.Name is "BeginInvoke"
                && member.DeclaringType?.BaseType == typeof(MulticastDelegate);

            if (parameter.IsOptional
                || parameter.HasDefaultValue
                || (!generatedDelegateStart && index != parameters.Length - 1))
            {
                violations.Add(name);
            }
        }
    }
}
