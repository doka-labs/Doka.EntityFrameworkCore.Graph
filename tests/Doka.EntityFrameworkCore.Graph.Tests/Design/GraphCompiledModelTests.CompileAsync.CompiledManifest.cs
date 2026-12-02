namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphCompiledModelTests
{
    [Fact]
    public async Task CompileAsync_CompiledManifest_BindsActualHostTypesAfterTheSameAssemblyChangesVersion()
    {
        // Arrange
        const string hostSource =
            """
            using System;
            using System.Reflection;
            using Doka.EntityFrameworkCore.Graph;
            using Doka.EntityFrameworkCore.MySql;
            using Microsoft.EntityFrameworkCore;
            [assembly: AssemblyVersion("__VERSION__")]
            namespace VersionedHost;
            public sealed class Access : GraphAccess<Guid, Guid> { }
            public sealed class Scope { public Guid Id { get; set; } }
            public sealed class Node { public Guid ScopeId { get; set; } public Guid Id { get; set; } }
            public sealed class Link
            {
                public long StorageId { get; set; }
                public Guid ScopeId { get; set; }
                public Guid From { get; set; }
                public Guid To { get; set; }
            }
            public static class Mapping
            {
                public static void Configure(ModelBuilder model)
                {
                    model.Entity<Scope>().ToTable("VersionScopes").UseStorageEngine("InnoDB").HasKey(row => row.Id);
                    model.Entity<Scope>().Property(row => row.Id).ValueGeneratedNever();
                    model.Entity<Node>().ToTable("VersionNodes").UseStorageEngine("InnoDB")
                        .HasKey(row => new { row.ScopeId, row.Id });
                    model.Entity<Node>().Property(row => row.Id).ValueGeneratedNever();
                    model.Entity<Link>().ToTable("VersionLinks").UseStorageEngine("InnoDB")
                        .HasKey(row => row.StorageId);
                    model.HasGraph<Access>(graph =>
                    {
                        graph.HasIdentity("versioned-host").IsDirected();
                        graph.Instances<Scope>(row => row.HasGraphKey(value => value.Id));
                        graph.Nodes<Node>(row => row.HasGraphKey(value => value.ScopeId)
                            .HasNodeKey(value => value.Id));
                        graph.Edges<Link>(row => row.HasGraphKey(value => value.ScopeId)
                            .HasSource(value => value.From).HasTarget(value => value.To));
                    });
                }
            }
            """;

        using var compiler = new GraphCompilerDriver();
        using var fixture = new OfflineModelFixture();
        var oldLoad = new SharedProductLoadContext();
        var currentLoad = new SharedProductLoadContext();

        try
        {
            var oldResult = await compiler.CompileAsync(
                new Dictionary<string, string>
                {
                    ["Host.cs"] = hostSource.Replace("__VERSION__", "1.0.0.0", StringComparison.Ordinal),
                },
                additionalReferences: null,
                assemblyName: "GraphAcceptanceVersionedHost",
                cancellationToken: TestContext.Current.CancellationToken);

            var currentResult = await compiler.CompileAsync(
                new Dictionary<string, string>
                {
                    ["Host.cs"] = hostSource.Replace("__VERSION__", "2.0.0.0", StringComparison.Ordinal),
                },
                additionalReferences: null,
                assemblyName: "GraphAcceptanceVersionedHost",
                cancellationToken: TestContext.Current.CancellationToken);

            var oldAssembly = oldResult.Load(oldLoad);
            var currentAssembly = currentResult.Load(currentLoad);
            var oldAccess = oldAssembly.GetType("VersionedHost.Access")!;
            var currentAccess = currentAssembly.GetType("VersionedHost.Access")!;
            var configure = oldAssembly
                .GetType("VersionedHost.Mapping")!
                .GetMethod("Configure")!
                .CreateDelegate<Action<ModelBuilder>>();

            await using var ordinary = fixture.Create(configure);
            var oldBinding = BindVersioned(ordinary, oldAccess);
            await using var services = GraphModelParityTests.DesignServices(ordinary);
            var options = new CompiledModelCodeGenerationOptions
            {
                ContextType = typeof(MappingContext),
                ModelNamespace = "GraphAcceptance.Versioned",
                Language = "C#",
                UseNullableReferenceTypes = true,
            };

            var generated = services
                .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
                .Select(options)
                .GenerateModel(
                    ordinary.GetService<IDesignTimeModel>()
                        .Model,
                    options);

            // Act
            var compiledResult = await compiler.CompileAsync(
                generated.ToDictionary(
                    file => file.Path,
                    file => file.Code),
                [currentResult.AssemblyPath],
                assemblyName: null,
                cancellationToken: TestContext.Current.CancellationToken);

            var generatedAssembly = compiledResult.Load(currentLoad);
            var modelType = generatedAssembly
                .GetTypes()
                .Single(type => typeof(IModel).IsAssignableFrom(type)
                    && type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

            var model = (IModel)modelType
                .GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!
                .GetValue(null)!;

            await using var compiled = fixture.Create(model: model);
            var currentBinding = BindVersioned(compiled, currentAccess);
            var descriptor = GraphModelMapping.Get(compiled.Model, currentAccess);
            var reference = currentBinding.InGraph(Guid.Empty)
                .Reference;

            _output.WriteLine(oldAssembly.FullName ?? "Unnamed old host assembly");
            _output.WriteLine(currentAssembly.FullName ?? "Unnamed current host assembly");
            _output.WriteLine("Generated against current host: " + compiledResult.ExitCode);

            // Assert
            Assert.Equal(
                oldAssembly.GetName()
                    .Name,
                currentAssembly.GetName()
                    .Name);

            Assert.Equal(
                new Version(1, 0, 0, 0),
                oldAssembly.GetName()
                    .Version);

            Assert.Equal(
                new Version(2, 0, 0, 0),
                currentAssembly.GetName()
                    .Version);

            Assert.Equal(oldAccess.FullName, currentAccess.FullName);
            Assert.NotSame(oldAccess, currentAccess);
            Assert.Equal(oldAccess, oldBinding.GetType());
            Assert.Equal(currentAccess, currentBinding.GetType());
            Assert.Equal(currentAccess, descriptor.AccessType);
            Assert.Same(currentAssembly, compiled.Model.FindEntityType("VersionedHost.Node")!.ClrType.Assembly);
            Assert.Equal(Guid.Empty, reference.Key);
            Assert.Equal(
                ordinary.Model.FindAnnotation("Doka:Graph:Manifest")!.Value,
                compiled.Model.FindAnnotation("Doka:Graph:Manifest")!.Value);

            Assert.Equal(0, fixture.Guard.OpenAttempts);
        }
        finally
        {
            oldLoad.Unload();
            currentLoad.Unload();
        }
    }
}
