namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class GraphMappingCompilationTests
{
    private const string Imports = """
                                   using System;
                                   using Doka.Graph;
                                   using Doka.EntityFrameworkCore.Graph;
                                   using Doka.EntityFrameworkCore.Graph.Tests;
                                   using Doka.EntityFrameworkCore.MySql;
                                   using Microsoft.EntityFrameworkCore;
                                   using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
                                   """;

    private const string Positive = """
                                    public static class PositiveControl
                                    {
                                        public static object Bind(MappingContext context)
                                        {
                                            var model = new ModelBuilder();
                                            MappingDefinitions.ConfigureAll(model);
                                            return context.Graph<ScimGraph>().InGraph(new ScopeKey(Guid.Empty, Guid.Empty)).Reference;
                                        }
                                    }
                                    """;

    private readonly ITestOutputHelper _output;

    public GraphMappingCompilationTests(
        ITestOutputHelper output
    )
    {
        _output = output;
    }

    [Theory]
    [InlineData("GC-D01.NotGraphAccess.cs.txt", "CS0311", null)]
    [InlineData("GC-D02.WrongKeyComposition.cs.txt", "CS0029", "CS1662")]
    [InlineData("GC-D03.WrongComponentShape.cs.txt", "CS0411", null)]
    [InlineData("GC-D04.WrongComponentType.cs.txt", "CS0411", null)]
    [InlineData("GC-D05.WrongOptionalPayload.cs.txt", "CS0411", null)]
    [InlineData("GC-D06.WrongDataProperty.cs.txt", "CS0411", null)]
    [InlineData("GC-D07.WrongScalarPayload.cs.txt", "CS0029", "CS1662")]
    [InlineData("GC-D08.WrongCostRead.cs.txt", "CS0266", "CS1662")]
    [InlineData("GC-D09.WrongDurationRead.cs.txt", "CS0029", "CS1662")]
    [InlineData("GC-D10.WrongTimeConverter.cs.txt", "CS1503", null)]
    [InlineData("GC-D11.WrongRecurrenceRead.cs.txt", "CS0029", "CS1662")]
    [InlineData("GC-D12.WrongHostOptions.cs.txt", "CS1503", null)]
    [InlineData("GC-D13.WrongHostBudgetValue.cs.txt", "CS0029", null)]
    [InlineData("GC-D14.WrongPrivateProofBuilder.cs.txt", "CS1061", null)]
    [InlineData("GC-D15.WrongFixedProofConfiguration.cs.txt", "CS1503", null)]
    public async Task ActualPublicPositiveControlPrecedesEachExactNegativeDiagnostic(
        string file,
        string firstCode,
        string? secondCode
    )
    {
        using var compiler = new GraphCompilerDriver();
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create();
        string[] expected = secondCode is null
            ? [firstCode]
            : [firstCode, secondCode];

        var positive = await compiler.CompileAsync(
            new Dictionary<string, string>
            {
                ["Positive.cs"] = Imports + Environment.NewLine + Positive,
            },
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        _output.WriteLine("Positive control: exit=" + positive.ExitCode + Environment.NewLine + positive.Output);
        var positiveReference = positive
            .Load()
            .GetType("PositiveControl")!
            .GetMethod("Bind")!
            .Invoke(null, [context]);

        var result = await compiler.CompileAsync(
            new Dictionary<string, string>
            {
                ["Negative.cs"] = Imports + Environment.NewLine + GraphCompilerDriver.CaseSource(file),
            },
            [positive.AssemblyPath],
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        _output.WriteLine(
            file
            + ": exit="
            + result.ExitCode
            + "; expected="
            + string.Join(",", expected)
            + "; actual="
            + string.Join(",", result.DiagnosticCodes)
            + Environment.NewLine
            + result.Output);

        Assert.True(positive.ExitCode == 0, positive.Output);
        Assert.Empty(positive.DiagnosticCodes);
        Assert.IsType<GraphReference<ScopeKey>>(positiveReference);
        Assert.True(result.ExitCode != 0, file + " unexpectedly compiled.");
        Assert.True(expected.SequenceEqual(result.DiagnosticCodes), file + Environment.NewLine + result.Output);
    }

    [Theory]
    [InlineData("canonical", "GX-MODEL-CANON")]
    [InlineData("private-conflict", "GX-PRIVATE-CONFLICT")]
    [InlineData("private-incomplete", "GX-PRIVATE-INCOMPLETE")]
    public async Task ModelOnlyFailuresCompileSuccessfullyThenRejectTheActualModel(
        string variant,
        string expectedCode
    )
    {
        using var compiler = new GraphCompilerDriver();
        var body = variant == "canonical"
            ? """
              model.HasGraph<WrongKeyGraph>(graph => {
                  graph.IsDirected();
                  graph.Instances<BasicScope>(row => row.HasGraphKey(value => value.Id));
                  graph.Nodes<BasicNode>(row => row.HasGraphKey(value => value.GraphId)
                      .HasNodeKey(value => value.Id));
              });
              """
            : "MappingDefinitions.DeclareBasic(model); model.HasGraph<BasicGraph>(graph => "
            + "graph.Nodes<BasicNode>(node => "
            + (variant == "private-conflict"
                ? "node.HasVersion(row => row.Revision)"
                + ".PrivateProofs(proof => proof.Version().ToTable(\"Conflict\"))"
                : "node.PrivateProofs(proof => proof.Version())")
            + "));";

        var source = Imports
            + """

              public static class InvalidMappingControl
              {
                  public static void Configure(ModelBuilder model)
                  {
                      MappingDefinitions.ConfigureBasicHost(model);
              """
            + body
            + "}}";

        var result = await compiler.CompileAsync(
            new Dictionary<string, string> { ["Invalid.cs"] = source },
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        _output.WriteLine(variant + ": compile exit=" + result.ExitCode + Environment.NewLine + result.Output);
        var configure = result
            .Load()
            .GetType("InvalidMappingControl")!
            .GetMethod("Configure")!
            .CreateDelegate<Action<ModelBuilder>>();

        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(configure);
        var error = Record.Exception(() => context.Model);
        _output.WriteLine(variant + ": model code=" + (error as GraphMappingException)?.DiagnosticCode);

        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Empty(result.DiagnosticCodes);
        Assert.Equal(
            expectedCode,
            Assert.IsType<GraphMappingException>(error)
                .DiagnosticCode);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
