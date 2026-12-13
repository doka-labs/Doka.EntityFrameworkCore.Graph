namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalSetTable
{
    internal override string Quote(
        string name
    ) => _sql.DelimitIdentifier(name);

    private static string[] CompleteColumns(
        IReadOnlyList<string> columns
    ) => columns
        .Concat(
            s_resultColumns.Where(column => !columns.Contains(column)))

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private GraphKeyComponentDescriptor? Coordinate(
        string name
    )
    {
        if (name.Length < 2
            || !int.TryParse(name.AsSpan(1), out var index))
        {
            return null;
        }

        var key = name[0] switch
        {
            'G' => _graphKey,
            'E' => _binding.Descriptor.Sources.First(source => source.Kind is GraphSourceKind.Edge)
                .Key,
            _ => _binding.Descriptor.Sources.First(source => source.Kind is GraphSourceKind.Node
                    or GraphSourceKind.HostNode)
                .Key,
        };

        return key!.Components[index];
    }

    private IEnumerable<string> GraphColumns() => _graphParts.Select((_, index) =>
        "G" + index.ToString(CultureInfo.InvariantCulture));

    internal override IEnumerable<string> GraphValues() => _graphParts.Select((_, index) =>
        $$"""@{{_parameterPrefix}}g{{index.ToString(CultureInfo.InvariantCulture)}}""");

    private IEnumerable<string> PrefixColumns() => (Installed
            ? s_installedPrefixColumns
            : s_temporaryPrefixColumns)
        .Concat(GraphColumns());

    private IEnumerable<string> PrefixValues(
        string sequence
    ) => (Installed
        ? new[] { $$"""@{{_parameterPrefix}}op""", sequence }
        : [sequence]).Concat(GraphValues());

    private string ScopePredicate() => $$"""
        {{
            (Installed
                ? $$"""{{Quote("OperationId")}} = @{{_parameterPrefix}}op"""
                : "1 = 1")
        }}{{
            string.Concat(
                GraphColumns()
                    .Select((column, index) => $$"""
                         AND {{Quote(column)}} =
                        @{{_parameterPrefix}}g{{index.ToString(CultureInfo.InvariantCulture)}}
                        """))
        }}
        """;

    private List<GraphRelationalWorkspaceParameter> ScopeParameters()
    {
        List<GraphRelationalWorkspaceParameter> result = [];

        if (Installed)
        {
            var owner = _binding.Descriptor.Workset.Model.FindEntityType(_binding.Descriptor.Workset.OwnerEntityName)!;
            result.Add(
                new GraphRelationalWorkspaceParameter(
                    _parameterPrefix + "op",
                    owner.FindProperty("OperationId")!.GetRelationalTypeMapping(),
                    _operation,
                    false));
        }

        // WHY: Pair each graph component with SQL parameter and column names derived from its exact position.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < _graphParts.Length; index++)
        {
            result.Add(
                Parameter(
                    "g" + index.ToString(CultureInfo.InvariantCulture),
                    "G" + index.ToString(CultureInfo.InvariantCulture),
                    _graphParts[index]));
        }

        return result;
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private GraphRelationalWorkspaceParameter Parameter(
        string name,
        string property,
        object? value
    )
    {
        var mapped = Metadata.FindProperty(property)!;

        return new GraphRelationalWorkspaceParameter(
            _parameterPrefix + name,
            mapped.GetRelationalTypeMapping(),
            value,
            mapped.IsNullable);
    }

    private Role Require(
        string address
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        return _roles.TryGetValue(address, out var role)
            ? role
            : throw new InvalidOperationException("The temporary result role was not created by this owner.");
    }

    private Task ExecuteAsync(
        string text,
        IReadOnlyList<GraphRelationalWorkspaceParameter> parameters,
        Action<long>? completed,
        CancellationToken cancellationToken,
        bool cleanup = false
    ) => GraphRelationalWorkspaceCommand.ExecuteAsync(
        _session,
        _execution,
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
        _execution,
        _dialect,
        _sql,
        text,
        parameters,
        population,
        completed,
        cancellationToken,
        cleanup);
}
