namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphCompiledModelTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly int[] s_indices1 = [1];

    private static readonly string[] s_namesFirstKindSecondLocalIdKindFirstLocalIdSecondKind =
    [
        "First.Kind", "Second.LocalId", "Kind", "First.LocalId", "Second.Kind",
    ];

    private static readonly string[] s_namesFromStorageId = ["FromStorageId"];
    private static readonly string[] s_namesKnownAlphaKnownBeta = ["KnownAlpha", "KnownBeta"];
    private static readonly string[] s_namesOperationId = ["OperationId"];
    private static readonly string[] s_namesOperationIdSequence = ["OperationId", "Sequence"];
    private static readonly string[] s_namesPublicId = ["PublicId"];
    private static readonly string[] s_namesStorageId = ["StorageId"];

    private readonly ITestOutputHelper _output;

    public GraphCompiledModelTests(
        ITestOutputHelper output
    )
    {
        _output = output;
    }

    internal static IModel ReadGeneratedModel(
        Assembly assembly
    )
    {
        var modelType = assembly
            .GetTypes()
            .Single(type => typeof(IModel).IsAssignableFrom(type)
                && type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

        return (IModel)modelType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
    }

    private static IReadOnlyCollection<ScaffoldedFile> GenerateModelFiles(
        IServiceProvider services,
        IModel design,
        string modelNamespace
    )
    {
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(MappingContext),
            ModelNamespace = modelNamespace,
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        return services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(design, options);
    }

    private static GraphAccess<Guid, Guid> BindVersioned(
        DbContext context,
        Type accessType
    ) => (GraphAccess<Guid, Guid>)typeof(GraphContextExtensions)
        .GetMethods(BindingFlags.Public | BindingFlags.Static)
        .Single(method => method is { Name: nameof(GraphContextExtensions.Graph), IsGenericMethodDefinition: true })
        .MakeGenericMethod(accessType)
        .Invoke(null, [context])!;

    /// <summary>Recognizes the mapped CLR type spelling in generated model source.</summary>
    [GeneratedRegex(@"typeof\(\s*(?:global::)?(?:GraphAcceptance\.KnownIdentity\.)?MappedRow\s*\)")]
    private static partial Regex KnownMappedRowType();

    /// <summary>Defines broad canonical nodes independently of their physical source identities.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BroadStorageGraph : GraphAccess<string, string>;

    /// <summary>Supplies an explicitly filtered graph-instance population.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BroadStorageScope
    {
        /// <summary>Gets or sets the finite physical scope identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the complete native graph coordinate.</summary>
        public string Key { get; set; } = string.Empty;
    }

    /// <summary>Retains complete scope and node values outside the physical operation key.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BroadStorageNode
    {
        /// <summary>Gets or sets the finite physical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the complete native graph coordinate.</summary>
        public string Scope { get; set; } = string.Empty;

        /// <summary>Gets or sets the complete native node coordinate.</summary>
        public string Key { get; set; } = string.Empty;
    }

    private sealed class SharedProductLoadContext : AssemblyLoadContext
    {
        internal SharedProductLoadContext() : base(isCollectible: true) { }

        protected override Assembly? Load(
            AssemblyName assemblyName
        ) => Default.Assemblies.FirstOrDefault(assembly
            => AssemblyName.ReferenceMatchesDefinition(assembly.GetName(), assemblyName));
    }
}
