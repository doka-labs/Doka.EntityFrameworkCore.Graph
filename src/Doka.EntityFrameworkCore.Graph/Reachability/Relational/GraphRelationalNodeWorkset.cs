namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Owns three native frontier roles or qualified canonical discovery ranges for one pair operation.</summary>
internal sealed partial class GraphRelationalNodeWorkset<TNodeKey> : GraphWorkset<TNodeKey>
    where TNodeKey : notnull
{
    private readonly GraphBinding _binding;
    private readonly GraphRelationalWorkspaceDialect _dialect;
    private readonly bool _discoveryRounds;
    private readonly Dictionary<string, GraphNativeValueFacts> _facts = new(StringComparer.Ordinal);

    private readonly GraphKeyDescriptor? _graph;

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private readonly object?[] _graphParts;
    private readonly GraphKeyDescriptor _key;
    private readonly IEntityType _metadata;
    private readonly Guid _operation = Guid.NewGuid();
    private readonly List<Role> _roles = [];
    private readonly GraphRelationalReadSession _session;
    private readonly ISqlGenerationHelper _sql;
    private long _continuation;
    private Role _current = null!;
    private bool _disposed;
    private Role _next = null!;
    private string? _owner;
    private bool _ownerClaimed;
    private bool _portionActive;
    private long _retained;
    private long _roundAdded;
    private long _roundEnd;
    private long _roundStart;
    private long _sequence;
    private bool _uncertainOwner;
    private bool _uncertainTemporary;
    private Role _visited = null!;

    private GraphRelationalNodeWorkset(
        GraphBinding binding,
        GraphInstanceKey graph,
        GraphRelationalReadSession session,
        GraphRelationalWorkspaceDialect dialect,
        bool discoveryRounds
    )
    {
        _binding = binding;
        _discoveryRounds = discoveryRounds;
        _session = session;
        _dialect = dialect;
        _sql = session.Context.GetService<ISqlGenerationHelper>();
        _metadata = binding.Descriptor.Workset.Model.FindEntityType(binding.Descriptor.Workset.NodeEntityName)
            ?? throw new GraphMappingException("The complete native node-frontier carrier is absent.");

        _key = binding.Descriptor.Sources.First(source => source.Kind is GraphSourceKind.Node
                or GraphSourceKind.HostNode)
            .Key!;

        _graph = binding.Descriptor.Sources.FirstOrDefault(source => source.GraphKey is not null)
            ?.GraphKey;

        _graphParts = _graph is null
            ? []
            : GraphRelationalProjection.Split(_graph, graph);

        session.Execution.Retain(1);
    }

    private bool Installed => _binding.Descriptor.Workset.IsInstalled;
    private GraphExecutionScope Execution => _session.Execution;

    /// <summary>Uses the source's existing native session rather than acquiring a competing connection lease.</summary>
    internal static async ValueTask<GraphWorkset<TNodeKey>> CreateAsync(
        GraphBinding binding,
        GraphInstanceKey graph,
        GraphRelationalReadSession session,
        GraphRelationalWorkspaceDialect dialect,
        CancellationToken cancellationToken,
        bool discoveryRounds = false
    )
    {
        var workset = new GraphRelationalNodeWorkset<TNodeKey>(binding, graph, session, dialect, discoveryRounds);

        try
        {
            await workset
                .InitializeAsync(cancellationToken)
                .ConfigureAwait(false);

            return workset;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(
                await GraphReadCleanup
                    .CaptureAsync(workset, primary)
                    .ConfigureAwait(false));

            throw;
        }
    }

    private async Task InitializeAsync(
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        var descriptor = _binding.Descriptor.Workset;

        if (Installed)
        {
            await _session
                .RequireReadViewAsync(descriptor.NodeStorageEntities.ToArray(), cancellationToken)
                .ConfigureAwait(false);
        }

        foreach (var property in _metadata.GetProperties())
        {
            if (Coordinate(property.Name) is { } coordinate)
            {
                var installed = Installed
                    ? descriptor.Model.FindEntityType(descriptor.VisitedEntityName)!
                        .FindProperty(property.Name)
                    : null;

                _facts.Add(
                    property.Name,
                    await _session
                        .QualifyWorkspaceCoordinateAsync(
                            _binding.Descriptor,
                            coordinate,
                            cancellationToken,
                            installed ?? property)
                        .ConfigureAwait(false));
            }
        }

        if (Installed)
        {
            var owner = descriptor.Model.FindEntityType(descriptor.OwnerEntityName)!;
            _owner = _sql.DelimitIdentifier(owner.GetTableName()!, owner.GetSchema());
            _uncertainOwner = true;
            var columns = GraphColumns()
                .Prepend("OperationId")
                .ToArray();

            await ExecuteAsync(
                    $$"""
                    INSERT INTO {{_owner}} ({{Join(columns)}})
                    VALUES ({{string.Join(", ", columns.Select(ParameterName))}})
                    """,
                    ScopeParameters(),
                    affected =>
                    {
                        RequireCount(affected, 1);
                        _ownerClaimed = true;
                        _uncertainOwner = false;
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }

        _visited = await CreateRoleAsync("Visited", cancellationToken)
            .ConfigureAwait(false);

        // WHY: The candidate aliases its frontier to discovery ranges in the single canonical relation.
        // Retained identity and native collation remain identical to the reference's Visited role.
        _current = _discoveryRounds
            ? _visited
            : await CreateRoleAsync("Current", cancellationToken)
                .ConfigureAwait(false);

        _next = _discoveryRounds
            ? _visited
            : await CreateRoleAsync("Next", cancellationToken)
                .ConfigureAwait(false);
    }

    private IEnumerable<string> GraphColumns() => _graphParts.Select((_, index) =>
        "G" + index.ToString(CultureInfo.InvariantCulture));

    private IEnumerable<string> KeyColumns() => _key.Components.Select((_, index) =>
        "K" + index.ToString(CultureInfo.InvariantCulture));

    private string[] Columns() => ["OperationId", "Sequence", .. GraphColumns(), .. KeyColumns()];

    private string Quote(
        string name
    ) => _sql.DelimitIdentifier(name);

    private string Join(
        IEnumerable<string> names
    ) => string.Join(", ", names.Select(Quote));

    private static string ParameterName(
        string name
    ) => $$"""@dgp_{{name}}""";

    private string Scope(
        string? alias = null
    ) => string.Join(
        " AND ",
        GraphColumns()
            .Prepend("OperationId")
            .Select(name => $$"""
                {{
                    (alias is null
                        ? ""
                        : $$"""{{Quote(alias)}}.""")
                }}{{Quote(name)}} = {{ParameterName(name)}}
                """));

    private List<GraphRelationalWorkspaceParameter> ScopeParameters()
    {
        List<GraphRelationalWorkspaceParameter> values = [Parameter("OperationId", _operation)];

        // WHY: Pair graph values with their exact positional SQL parameter names.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < _graphParts.Length; index++)
        {
            values.Add(Parameter("G" + index.ToString(CultureInfo.InvariantCulture), _graphParts[index]));
        }

        return values;
    }

    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    private GraphRelationalWorkspaceParameter Parameter(
        string property,
        object? value,
        string? name = null
    )
    {
        var mapping = _metadata.FindProperty(property)!;

        return new GraphRelationalWorkspaceParameter(
            "dgp_" + (name ?? property),
            mapping.GetRelationalTypeMapping(),
            value,
            mapping.IsNullable);
    }

    private Task ExecuteAsync(
        string text,
        IReadOnlyList<GraphRelationalWorkspaceParameter> parameters,
        Action<long>? completed,
        CancellationToken cancellationToken,
        bool cleanup = false
    ) => GraphRelationalWorkspaceCommand.ExecuteAsync(
        _session,
        Execution,
        text,
        parameters,
        completed,
        cancellationToken,
        cleanup);

    private Task ExecuteChangedAsync(
        string text,
        IReadOnlyList<GraphRelationalWorkspaceParameter> parameters,
        GraphRelationalWorkspacePopulation population,
        Action<long>? completed,
        CancellationToken cancellationToken,
        bool cleanup = false
    ) => GraphRelationalWorkspaceCommand.ExecuteOwnedAsync(
        _session,
        Execution,
        _dialect,
        _sql,
        text,
        parameters,
        population,
        completed,
        cancellationToken,
        cleanup);

    private void Validate(
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _binding.Validate();
        _session.Validate(Execution, cancellationToken);
    }

    private static void RequireCount(
        long actual,
        long expected
    )
    {
        if (actual != expected)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.SessionChanged,
                "The actual private node-frontier population changed outside its operation owner.");
        }
    }
}
