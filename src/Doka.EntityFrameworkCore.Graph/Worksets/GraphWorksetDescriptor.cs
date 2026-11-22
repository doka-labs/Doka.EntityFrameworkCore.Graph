namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Addresses predeclared typed query rows and optional explicitly installed workspace tables.</summary>
internal sealed partial class GraphWorksetDescriptor
{
    internal const string AnnotationName = "Doka:Graph:Workset";
    internal const string OperationalAnnotationName = "Doka:Graph:Workset:Operational";
    private static readonly string[] s_installedNodeRoles = ["Owner", "Visited", "Current", "Next"];
    private readonly GraphModelDescriptor? _definition;
    private readonly GraphProviderModelFacts? _nativeFacts;

    private readonly IReadOnlyList<GraphSourceDescriptor> _sources;

    internal GraphWorksetDescriptor(
        string identity,
        IModel model,
        IReadOnlyList<GraphSourceDescriptor>? sources = null,
        GraphProviderModelFacts? nativeFacts = null,
        GraphModelDescriptor? definition = null
    )
    {
        Prefix = Name(identity);
        Model = model;
        _sources = sources ?? [];
        _nativeFacts = nativeFacts;
        _definition = definition;
    }

    internal string Prefix { get; }
    internal IModel Model { get; }
    internal string HeaderEntityName => Prefix + ":Header";
    internal string NodeEntityName => Prefix + ":Node";
    internal string ResultEntityName => Prefix + ":Result";
    internal static IReadOnlyList<string> ResultRoles { get; } = ["Visited", "Current", "Next"];

    internal IEnumerable<IEntityType> InstalledResultEntities => !IsInstalled
        ? []
        : ResultRoles
            .Select(role => Model.FindEntityType(ResultStorageEntityName(role))
                ?? throw Invalid("An explicitly installed operation-result role is absent."));

    internal string OwnerEntityName => Prefix + ":Owner";
    internal string VisitedEntityName => Prefix + ":Visited";
    internal string CurrentEntityName => Prefix + ":Current";
    internal string NextEntityName => Prefix + ":Next";
    internal bool IsInstalled => Model.FindEntityType(OwnerEntityName) is not null;

    /// <summary>Includes the existing operation owner in the native facts consumed by installed results.</summary>
    internal IEnumerable<IEntityType> InstalledResultStorageEntities => !IsInstalled
        ? []
        : InstalledResultEntities.Prepend(Model.FindEntityType(OwnerEntityName)!);

    internal string ObservedOwnerEntityName => ObservedOwnerName(Prefix);

    /// <summary>Gets only the four mapped tables owned by ordinary node worksets.</summary>
    internal IEnumerable<IEntityType> NodeStorageEntities => new[]
        {
            OwnerEntityName, VisitedEntityName, CurrentEntityName, NextEntityName,
        }
        .Select(Model.FindEntityType)
        .OfType<IEntityType>();

    /// <summary>Gets the finite observed inventory; missing declared siblings are never a temporary fallback.</summary>
    internal IEnumerable<IEntityType> InstalledObservedEntities
    {
        get
        {
            if (!IsInstalled)
            {
                return [];
            }

            var sources = GraphInstalledObservedLayout.Sources(
                _definition
                ?? throw Invalid("Installed observed inventory requires its actual definition."));

            return sources.Count == 0
                ? []
                : new[] { ObservedOwnerEntityName }
                    .Concat(sources.Select(source => ObservedEntityName(source.Path)))
                    .Select(name => Model.FindEntityType(name)
                        ?? throw Invalid("A declared installed observed owner or source row is missing."));
        }
    }

    internal IReadOnlyList<IEntityType> Entities => Model
        .GetEntityTypes()
        .Where(entity => entity.Name.StartsWith(Prefix + ":", StringComparison.Ordinal))
        .ToArray();

    /// <summary>Gets owned parameter carriers whose live mappings participate in stored binding integrity.</summary>
    internal IEnumerable<IEntityType> LiteralCarriers => Model
        .GetEntityTypes()
        .Where(entity =>
            entity.Name.StartsWith(Prefix + ":Literal:", StringComparison.Ordinal)
            && entity.FindAnnotation(AnnotationName)
                ?.Value is true);

    internal string AddressEntityName(
        string sourceEntityName
    ) => Prefix + ":Address:" + Name(sourceEntityName);

    internal string ObservedEntityName(
        string sourcePath
    ) => ObservedRowName(Prefix, sourcePath);

    internal static string ObservedOwnerName(
        string prefix
    ) => prefix + ":ObservedOwner";

    internal static string ObservedRowName(
        string prefix,
        string sourcePath
    ) => prefix + ":Observed:" + Name(sourcePath);

    private static GraphMappingException Invalid(
        string message
    ) => new(GraphMappingFailureReason.InvalidManifest, message);

    internal static string Name(
        string identity
    ) => "Doka.Graph.Workset."
        + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
}
