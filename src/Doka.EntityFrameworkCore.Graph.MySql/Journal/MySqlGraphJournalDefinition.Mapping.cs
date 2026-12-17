namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class MySqlGraphJournalDefinition
{
    internal const string OwnerAnnotation = "Doka:Graph:MariaDbJournalOwner";
    internal const string AnnotationName = "Doka:Graph:MariaDbJournal";

    // WHY: A trigger revision must produce an EF difference even when every physical name is unchanged.
    // Neither ':' nor '|' can occur in an identifier. Unprefixed snapshots select the original trigger bodies.
    private const string CurrentVersion = "v2:";

    // WHY: MySQL needs a different installation guard, catalog and admission query. Replay
    // migrations from their snapshot without consulting a current connection or server version.
    private const string MySqlVersion = "mysql-v2:";
    private string? _snapshot;

    /// <summary>Returns the immutable migration identity shared by snapshots and manual activation checks.</summary>
    internal string Serialize()
    {
        if (Volatile.Read(ref _snapshot) is { } cached)
        {
            return cached;
        }

        var coordinates = string.Join(
            '|',
            InstanceTable,
            InstanceKey,
            NodeTable,
            NodeScope,
            NodeKey,
            EdgeTable,
            EdgeScope,
            Source,
            Target);

        var version = IsMySql
            ? MySqlVersion
            : CurrentVersion;

        var snapshot = Legacy
            ? coordinates
            : version + coordinates;

        return Interlocked.CompareExchange(ref _snapshot, snapshot, null) ?? snapshot;
    }

    internal static MySqlGraphJournalDefinition Parse(
        string? value
    )
    {
        ArgumentNullException.ThrowIfNull(value);

        var legacy = !value.Contains(':');

        var mySql = value.StartsWith(MySqlVersion, StringComparison.Ordinal);
        var version = mySql
            ? MySqlVersion
            : CurrentVersion;

        if (!legacy
            && !value.StartsWith(version, StringComparison.Ordinal))
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.InvalidManifest,
                "The graph journal snapshot specifies an unknown trigger revision.");
        }

        var coordinates = legacy
            ? value
            : value[version.Length..];

        if (coordinates.Split('|') is not [var i, var id, var n, var ns, var key, var e, var es, var from, var to])
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.InvalidManifest,
                "The graph journal requires nine physical coordinates.");
        }

        return new MySqlGraphJournalDefinition(
            i,
            id,
            n,
            ns,
            key,
            e,
            es,
            from,
            to,
            legacy,
            mySql)
        {
            _snapshot = value,
        };
    }

    /// <summary>Caches only immutable physical coordinates on the actual EF model, never a tenant lease.</summary>
    internal static MySqlGraphJournalDefinition? Resolve(
        DbContext context,
        string identity
    )
    {
        var model = context.Model;

        if (model.FindAnnotation(AnnotationName)
                ?.Value is not string value)
        {
            return Find(context);
        }

        if (model.FindAnnotation(OwnerAnnotation)
                ?.Value is not string owner
            || owner != identity)
        {
            return null;
        }

        var definition = model.GetOrAddRuntimeAnnotationValue(AnnotationName, static text => Parse(text), value);

        if (Find(context) is { } manual
            && manual.Serialize() != value)
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.SchemaConflict,
                "Explicit journal activation conflicts with the graph model.");
        }

        return definition;
    }

    internal static bool Supports(
        GraphModelDescriptor descriptor
    ) => descriptor is { IsMultigraph: false, AllowSelfEdges: true } && IsStatic(descriptor);

    /// <summary>Accepts a directed graph whose three sources alone determine every path.</summary>
    internal static bool IsStatic(
        GraphModelDescriptor descriptor
    ) => descriptor is
    {
        Kind: GraphKind.Directed, Adjacency: null, Workset.IsInstalled: false, Sources.Count: 3,
        HostReadProofs.Count: 0, NodeIndexes.Count: 0, PrivateInstanceProofs: null,
    };

    internal static string? Column(
        GraphKeyDescriptor? key,
        IRelationalTypeMappingSource? mappings = null
    ) => key is
        {
            BindingKind: not GraphEndpointBindingKind.PrincipalJoin,
            Split: null, Properties.Count: 1,
            Components: [{ Property: { Metadata: var property, NativeFacts: [{ ColumnName: { } name }] } }],
        }

        // WHY: Runtime type mappings are unavailable during finalization. Resolve the same
        // physical property through EF's mapping source before the runtime model exists.
        && (mappings is null
            ? property.GetTypeMapping()
            : mappings.FindMapping(property)) is { Converter: null }
            ? name
            : null;
}
