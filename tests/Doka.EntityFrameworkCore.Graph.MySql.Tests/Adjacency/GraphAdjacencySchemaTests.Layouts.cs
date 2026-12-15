namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencySchemaTests
{
    /// <summary>Uses every actual layout in simple and named multigraph mode.</summary>
    public static TheoryData<string, string, bool> Layouts => Cases();

    /// <summary>Separates native self aliases from two-orientation originals in every layout and mode.</summary>
    public static TheoryData<string, string, bool, bool> Orientations
    {
        get
        {
            var cases = new TheoryData<string, string, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in new[] { "native", "nodes", "originals", "both" })
                {
                    foreach (var named in new[] { false, true })
                    {
                        cases.Add(target.Alias, layout, named, false);
                        cases.Add(target.Alias, layout, named, true);
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Exercises joined principals, deduplicated aliases and disjoint literal families.</summary>
    public static TheoryData<string, string, bool, string> EndpointBindings
    {
        get
        {
            var cases = new TheoryData<string, string, bool, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in new[] { "native", "nodes", "originals", "both" })
                {
                    foreach (var named in new[] { false, true })
                    {
                        cases.Add(target.Alias, layout, named, "joined");
                        cases.Add(target.Alias, layout, named, "aliases");
                        cases.Add(target.Alias, layout, named, "families");
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Separates custom native kind constants from their structural enum representation.</summary>
    public static TheoryData<string, string, bool, string, bool> MappedKinds
    {
        get
        {
            var cases = new TheoryData<string, string, bool, string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in new[] { "native", "nodes", "originals", "both" })
                {
                    foreach (var named in new[] { false, true })
                    {
                        foreach (var directed in new[] { false, true })
                        {
                            cases.Add(target.Alias, layout, named, "text-kind", directed);
                            cases.Add(target.Alias, layout, named, "number-kind", directed);
                        }
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Uses every explicitly selected native MariaDB target.</summary>
    public static TheoryData<string> Targets
    {
        get
        {
            var cases = new TheoryData<string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias);
            }

            return cases;
        }
    }

    /// <summary>Separates failure in stored-before evidence from derived-orientation validation.</summary>
    public static TheoryData<string, string, bool, bool> ReaderFailures
    {
        get
        {
            var cases = new TheoryData<string, string, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in new[] { "native", "nodes", "originals", "both" })
                {
                    foreach (var named in new[] { false, true })
                    {
                        cases.Add(target.Alias, layout, named, false);
                        cases.Add(target.Alias, layout, named, true);
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Uses each layout with an actual generated compact role.</summary>
    public static TheoryData<string, string, bool> GeneratedLayouts
    {
        get
        {
            var cases = new TheoryData<string, string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in new[] { "nodes", "originals", "both" })
                {
                    cases.Add(target.Alias, layout, false);
                    cases.Add(target.Alias, layout, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Uses the two layouts with actual compact-original maps in both graph modes.</summary>
    public static TheoryData<string, string, bool> OriginalLayouts
    {
        get
        {
            var cases = new TheoryData<string, string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in new[] { "originals", "both" })
                {
                    cases.Add(target.Alias, layout, false);
                    cases.Add(target.Alias, layout, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Gets independent protected, wrong-scope, contradictory and ordinary address cases.</summary>
    public static TheoryData<string, int> OwnedAddressCases
    {
        get
        {
            var cases = new TheoryData<string, int>();
            var targets = MariaDbTarget.Selected();

            // WHY: Retain each selected target's catalog order while assigning independent address cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < targets.Count; targetIndex++)
            {
                for (var variant = 0; variant < 4; variant++)
                {
                    cases.Add(targets[targetIndex].Alias, variant);
                }
            }

            return cases;
        }
    }

    private static TheoryData<string, string, bool> Cases()
    {
        var cases = new TheoryData<string, string, bool>();

        var selectedTargets = MariaDbTarget.Selected();

        // WHY: Preserve catalog order when generating each selected native target's test cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
        {
            var target = selectedTargets[targetIndex];
            foreach (var layout in new[] { "native", "nodes", "originals", "both" })
            {
                cases.Add(target.Alias, layout, false);
                cases.Add(target.Alias, layout, true);
            }
        }

        return cases;
    }

    private static Task ChangeReverseTargetAsync(
        NativeContext host,
        GraphModelDescriptor descriptor,
        CancellationToken cancellationToken
    ) => ChangeArcEndpointAsync(host, descriptor, GraphAdjacencyEndpointSide.To, 1, cancellationToken);

    private static async Task ChangeArcEndpointAsync(
        NativeContext host,
        GraphModelDescriptor descriptor,
        GraphAdjacencyEndpointSide side,
        byte orientation,
        CancellationToken cancellationToken
    )
    {
        var role = descriptor.IsMultigraph
            ? GraphAdjacencyTableRole.MultiArc
            : GraphAdjacencyTableRole.SimpleArc;

        var table = Table(host, descriptor, role);
        var prefix = side is GraphAdjacencyEndpointSide.From
            ? "F"
            : "T";

        var compactColumn = side is GraphAdjacencyEndpointSide.From
            ? "FromNode"
            : "ToNode";

        var position = orientation.ToString(CultureInfo.InvariantCulture);

        if (descriptor.Adjacency!.Tables.Any(item => item.Role is GraphAdjacencyTableRole.CompactNode))
        {
            await ExecuteAsync(
                host,
                $$"""
                UPDATE {{table}} SET `{{compactColumn}}` = (SELECT `Node` FROM {{
                    Table(host, descriptor, GraphAdjacencyTableRole.CompactNode)
                }}
                WHERE `S2` = 7 AND `Generation` = 1 AND `N0` = 3 AND `N1` = 'isolate')
                WHERE `S2` = 7 AND `Generation` = 1 AND `Orientation` = {{position}}
                """,
                cancellationToken);

            return;
        }

        var endpoint = descriptor.Adjacency.Endpoints.Single(item => item.Side == side);
        var mapping = host.Model.FindEntityType(
                descriptor.Adjacency.Tables.Single(item => item.Role == role)
                    .EntityName)
            ?? throw new InvalidOperationException("The native arc fixture lost its actual metadata.");

        var values = IsolatedEndpointValues(endpoint, mapping, prefix);
        var sql = host.GetService<ISqlGenerationHelper>();
        var store = StoreObjectIdentifier.Table(
            mapping.GetTableName() ?? throw new InvalidOperationException("The native fixture lost its actual table."),
            mapping.GetSchema());

        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
        var assignments = new List<string>(values.Count);

        foreach (var (property, value) in values)
        {
            var name = "corrupt" + assignments.Count.ToString(CultureInfo.InvariantCulture);
            var column = property.GetColumnName(store)
                ?? throw new InvalidOperationException("The native fixture lost an actual mapped column.");

            assignments.Add($$"""{{sql.DelimitIdentifier(column)}} = @{{name}}""");
            command.Parameters.Add(
                property
                    .GetRelationalTypeMapping()
                    .CreateParameter(command, name, value, property.IsNullable));
        }

        command.CommandText = $$"""
            UPDATE {{table}} SET {{string.Join(", ", assignments)}}
            WHERE `S2` = 7 AND `Generation` = 1 AND `Orientation` = {{position}}
            """;

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static Dictionary<IProperty, object?> IsolatedEndpointValues(
        GraphAdjacencyEndpointWitnessDescriptor endpoint,
        IEntityType mapping,
        string prefix
    )
    {
        var values = new Dictionary<IProperty, object?>();

        for (var index = 0; index < endpoint.PrincipalTuple.Count; index++)
        {
            values[endpoint.WitnessTuple[index].Metadata] = endpoint.PrincipalTuple[index].Name switch
            {
                nameof(NodeRow.Graph) => 7L,
                nameof(NodeRow.Tenant) => 11L,
                nameof(NodeRow.Physical) => s_isolate,
                nameof(NodeRow.Name) => "isolate",
                _ => throw new InvalidOperationException("The fixture omitted an actual native principal field."),
            };
        }

        var kind = mapping.FindProperty(prefix + "0")
            ?? throw new InvalidOperationException("The literal endpoint coordinate is absent.");

        var identity = mapping.FindProperty(prefix + "1")
            ?? throw new InvalidOperationException("The mapped endpoint coordinate is absent.");

        values[kind] = (byte)3;
        values[identity] = "isolate";

        return values;
    }

    /// <summary>Requires a real fixture input batch before the subject operation begins.</summary>
    private static MySqlGraphRows<object?[]> FixtureBatch(
        MySqlGraphRows<object?[]>? rows
    ) => rows ?? throw new InvalidOperationException("The fixture requires a scalar input batch.");

    /// <summary>Requires one known fixture input without asserting the subject operation's behavior.</summary>
    private static T FixtureSingle<T>(
        IReadOnlyList<T> values
    ) => values is { Count: 1 }
        ? values[0]
        : throw new InvalidOperationException("The fixture requires exactly one current input witness.");

    /// <summary>Requires enabled retained-state accounting for a fixture that measures ownership.</summary>
    private static long FixtureRetained(
        GraphExecutionScope execution
    ) => execution.RetainedRecords
        ?? throw new InvalidOperationException("The fixture requires enabled retained-state accounting.");

    /// <summary>Requires the actual target produced by fixture bootstrap before population.</summary>
    private static ulong FixtureTarget(
        MySqlGraphWriteProtection protection
    ) => protection.GenerationState.TargetGeneration
        ?? throw new InvalidOperationException("The fixture requires its actual bootstrap target.");
}
