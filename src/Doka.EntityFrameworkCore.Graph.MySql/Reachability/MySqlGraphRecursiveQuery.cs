namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Executes a flat native identity fixpoint and its predeclared complete status row.</summary>
internal static class MySqlGraphRecursiveQuery
{
    internal static async ValueTask<GraphReachabilityExploration> ExecuteAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
        MySqlGraphRecursiveShape shape,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        execution.Checkpoint(cancellationToken);
        var start = await source
            .InspectNodeAsync(request.Source, execution, cancellationToken)
            .ConfigureAwait(false);

        var target = await source
            .InspectNodeAsync(request.Target, execution, cancellationToken)
            .ConfigureAwait(false);

        if (!start.Exists
            || !target.Exists)
        {
            throw new GraphReferenceException(
                GraphReferenceRole.Node,
                "A required node is absent from the qualified graph population.");
        }

        var session = source.GetInitializedSession(execution, cancellationToken);
        RequireServer(session.RuntimeFacts);
        var header = request.Binding.Descriptor.Workset.Model.FindEntityType(
                request.Binding.Descriptor.Workset.HeaderEntityName)
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The model has no predeclared native recursive status root.");

        var sql = new Statement(session, shape, request.Binding.Descriptor.Kind);
        var text = sql.Build(request.Binding.GraphInstance, request.Source, request.Target, request.Direction, header);
        MySqlGraphRecursiveResult result;
        execution.Retain(2);

        try
        {
            result = await ReadStatusAsync(session, text, sql.Parameters, header, cancellationToken)
                .ConfigureAwait(false);

            // WHY: MariaDB may return partial recursive rows with warning 1931. No intervening
            // table statement may clear its diagnostics, and max_error_count may hide stored warning rows.
            await RequireNoWarningsAsync(session, cancellationToken)
                .ConfigureAwait(false);

            session.Validate(cancellationToken);
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(GraphReadCleanup.Release(execution, 2, primary));

            throw;
        }

        execution.Release(2);
        execution.Checkpoint(cancellationToken);

        return new GraphReachabilityExploration(result.RequireAnswer(), GraphStopReason.Completed);
    }

    private static async ValueTask<MySqlGraphRecursiveResult> ReadStatusAsync(
        MySqlGraphSession session,
        string sql,
        IReadOnlyList<MySqlGraphParameter> parameters,
        IEntityType header,
        CancellationToken cancellationToken
    )
    {
        RelationalDataReader? reader = null;
        MySqlGraphRecursiveResult? result = null;
        Exception? failure = null;

        try
        {
            reader = await MySqlGraphCommand
                .ReadAsync(session, sql, parameters, cancellationToken)
                .ConfigureAwait(false);

            var values = reader.DbDataReader;

            if (!await values
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Incomplete();
            }

            result = new MySqlGraphRecursiveResult(
                MySqlGraphRecursiveResult.Read(values, 0, header, "GraphExists"),
                MySqlGraphRecursiveResult.Read(values, 1, header, "SourceExists"),
                MySqlGraphRecursiveResult.Read(values, 2, header, "TargetExists"),
                MySqlGraphRecursiveResult.Read(values, 3, header, "Reachable"),
                MySqlGraphRecursiveResult.Read(values, 4, header, "EndpointIntegrityValid"));

            if (await values
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Incomplete();
            }
        }
        catch (MySqlException primary) when (!session.RuntimeFacts.IsMariaDb && primary.Number == 3636)
        {
            // WHY: MySQL aborts the statement instead of returning MariaDB's warning-truncated
            // relation. Neither an exact nor an exploratory call may publish a partial answer.
            failure = new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The native recursive statement exceeded its server recursion limit.",
                primary);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);

        return result ?? throw Incomplete();
    }

    private static async ValueTask RequireNoWarningsAsync(
        MySqlGraphSession session,
        CancellationToken cancellationToken
    )
    {
        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            reader = await MySqlGraphCommand
                .ReadAsync(session, "SELECT @@warning_count", null, cancellationToken)
                .ConfigureAwait(false);

            if (!await reader
                    .DbDataReader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                || reader.DbDataReader.GetInt64(0) != 0)
            {
                throw Incomplete();
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
    }

    private static void RequireServer(
        MySqlGraphRuntimeFacts facts
    )
    {
        // WHY: MDEV-31214 fixed silent recursion truncation in10.11.5 and11.0.3.
        // Later branches inherit that diagnostic contract; native warning checks still run per query.
        if (facts.Capabilities.HasCompleteRecursiveDiagnostics)
        {
            return;
        }

        throw new GraphQueryException(
            GraphQueryFailureReason.QualificationUndetermined,
            "This native server has no qualified recursive completeness and diagnostics profile.");
    }

    private static GraphQueryException Incomplete() => new(
        GraphQueryFailureReason.QualificationUndetermined,
        "The native recursive statement did not establish a complete diagnostic-free result.");

    /// <summary>Builds only this closed recursive profile from actual mapped columns and typed parameters.</summary>
    private sealed class Statement
    {
        private readonly int _count;
        private readonly GraphKind _kind;
        private readonly IRelationalTypeMappingSource _mappings;
        private readonly List<MySqlGraphParameter> _parameters = [];
        private readonly MySqlGraphRecursiveShape _shape;
        private readonly ISqlGenerationHelper _sql;

        internal Statement(
            MySqlGraphSession session,
            MySqlGraphRecursiveShape shape,
            GraphKind kind
        )
        {
            _sql = session.Context.GetService<ISqlGenerationHelper>();
            _mappings = session.Context.GetService<IRelationalTypeMappingSource>();
            _shape = shape;
            _kind = kind;
            _count = shape.Node.Key!.Components.Count;
        }

        internal IReadOnlyList<MySqlGraphParameter> Parameters => _parameters;

        internal string Build<TNodeKey>(
            GraphInstanceKey graph,
            TNodeKey start,
            TNodeKey target,
            GraphTraversalDirection direction,
            IEntityType header
        )
        {
            var node = _shape.Node;
            var edge = _shape.Edge;
            var nodeScope = Scope(node, "n", graph, "gn");
            var edgeScope = Scope(edge, "e", graph, "ge");
            var graphExists = _shape.Instance is { } instance
                ? $$"""
                EXISTS (SELECT 1 FROM {{Table(instance)}} AS i WHERE
                 {{Scope(instance, "i", graph, "gi")}})
                """
                : "1 = 1";

            var startMatch = Match(node.Key!, start, "s", "start");
            var targetMatch = Match(node.Key!, target, "t", "target");
            var reachedTarget = MatchNames("r", "N", "t", "N");
            var from = direction is GraphTraversalDirection.Reverse
                ? "T"
                : "F";

            var to = direction is GraphTraversalDirection.Reverse
                ? "F"
                : "T";

            if (_kind is GraphKind.Undirected)
            {
                from = "F";
                to = "T";
            }

            if (edge.SourceKey is null
                || edge.TargetKey is null)
            {
                throw Incomplete();
            }

            var nodeSelect = SelectColumns(node, node.Key!.Components, "n", "N");
            var edgeSelect = $$"""
                {{
                    SelectColumns(edge, edge.SourceKey.Components, "e", "F")
                }}, {{
                    SelectColumns(edge, edge.TargetKey.Components, "e", "T")
                }}
                """;

            var valid = $$"""
                (EXISTS (SELECT 1 FROM dg_nodes AS f WHERE {{MatchNames("f", "N", "e", "F")}}) AND EXISTS
                 (SELECT 1 FROM dg_nodes AS t WHERE {{MatchNames("t", "N", "e", "T")}}))
                """;

            var arcs = ArcSelect(from, to, valid);

            if (_kind is GraphKind.Undirected)
            {
                arcs += $$"""
                     UNION ALL {{ArcSelect("T", "F", valid)}} WHERE NOT ({{MatchNames("e", "F", "e", "T")}})
                    """;
            }

            var names = Names("", "N");
            var reach = $$"""
                SELECT {{Names("n", "N")}} FROM dg_start AS n UNION DISTINCT SELECT {{Names("a", "B")}}
                 FROM dg_reach AS r JOIN dg_arcs AS a ON {{MatchNames("r", "N", "a", "A")}} WHERE
                 a.EndpointValid = 1
                """;

            var sourceExists = $$"""EXISTS (SELECT 1 FROM dg_nodes AS s WHERE {{startMatch}})""";
            var targetExists = $$"""EXISTS (SELECT 1 FROM dg_nodes AS t WHERE {{targetMatch}})""";
            var reachable = $$"""
                EXISTS (SELECT 1 FROM dg_reach AS r JOIN dg_nodes AS t ON {{reachedTarget}} WHERE
                 {{targetMatch}})
                """;

            var integrity = $$"""
                NOT EXISTS (SELECT 1 FROM dg_reach AS r JOIN dg_arcs AS a ON
                 {{MatchNames("r", "N", "a", "A")}} WHERE a.EndpointValid = 0)
                """;

            return $$"""
                WITH RECURSIVE dg_nodes AS (SELECT {{nodeSelect}} FROM {{Table(node)}} AS n WHERE
                 {{nodeScope}}), dg_edges AS (SELECT {{edgeSelect}} FROM {{Table(edge)}} AS e WHERE
                 {{edgeScope}}), dg_start AS (SELECT {{Names("s", "N")}} FROM dg_nodes AS s WHERE
                 {{startMatch}}), dg_arcs AS ({{arcs}}), dg_reach ({{names}}) AS ({{reach}})
                 SELECT {{Status(header, "GraphExists", graphExists)}}, {{
                     Status(header, "SourceExists", sourceExists)
                 }}, {{
                     Status(header, "TargetExists", targetExists)
                 }},
                 {{Status(header, "Reachable", reachable)}}, {{
                     Status(header, "EndpointIntegrityValid", integrity)
                 }}
                """;
        }

        private string ArcSelect(
            string from,
            string to,
            string valid
        ) => $$"""
            SELECT {{Rename("e", from, "A")}}, {{Rename("e", to, "B")}}, {{valid}} AS EndpointValid
             FROM dg_edges AS e
            """;

        private string Scope(
            GraphSourceDescriptor source,
            string alias,
            GraphInstanceKey graph,
            string prefix
        )
        {
            if (source.GraphKey is not { } key)
            {
                return "1 = 1";
            }

            var values = MySqlGraphProjection.Split(key, graph);
            var atoms = new string[values.Length];

            for (var index = 0; index < values.Length; index++)
            {
                var component = key.Components[index];
                var name = prefix + index.ToString(CultureInfo.InvariantCulture);
                var mapping = MySqlGraphProjection.NativeMapping(component, _mappings);
                _parameters.Add(new MySqlGraphParameter(name, mapping, values[index], false));
                atoms[index] = $$"""{{Coordinate(source, component, alias)}} = @{{name}}""";
            }

            return string.Join(" AND ", atoms);
        }

        // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
        // object.
        private string Match<TNodeKey>(
            GraphKeyDescriptor key,
            TNodeKey value,
            string alias,
            string prefix
        )
        {
            var values = MySqlGraphProjection.Split(key, value);
            var atoms = new string[values.Length];

            for (var index = 0; index < values.Length; index++)
            {
                var component = key.Components[index];
                var name = prefix + index.ToString(CultureInfo.InvariantCulture);
                _parameters.Add(
                    new MySqlGraphParameter(
                        name,
                        MySqlGraphProjection.NativeMapping(component, _mappings),
                        values[index],
                        false));

                atoms[index] = $$"""
                    {{alias}}.{{
                        Quote("N" + index.ToString(CultureInfo.InvariantCulture))
                    }} = @{{name}}
                    """;
            }

            return string.Join(" AND ", atoms);
        }

        private string SelectColumns(
            GraphSourceDescriptor source,
            IReadOnlyList<GraphKeyComponentDescriptor> components,
            string alias,
            string prefix
        ) => string.Join(
            ", ",
            components.Select((component, index) => $$"""
                {{Coordinate(source, component, alias)}} AS {{
                    Quote(prefix + index.ToString(CultureInfo.InvariantCulture))
                }}
                """));

        private string Coordinate(
            GraphSourceDescriptor source,
            GraphKeyComponentDescriptor component,
            string alias
        ) => component.Property is { } property
            ? Column(source, property, alias)
            : MySqlGraphProjection
                .NativeMapping(component, _mappings)
                .GenerateSqlLiteral(component.Literal!.Value);

        private string MatchNames(
            string left,
            string leftPrefix,
            string right,
            string rightPrefix
        ) => string.Join(
            " AND ",
            Enumerable
                .Range(0, _count)
                .Select(index => $$"""
                    {{left}}.{{
                        Quote(leftPrefix + index.ToString(CultureInfo.InvariantCulture))
                    }} = {{right}}.{{
                        Quote(rightPrefix + index.ToString(CultureInfo.InvariantCulture))
                    }}
                    """));

        private string Rename(
            string alias,
            string from,
            string to
        ) => string.Join(
            ", ",
            Enumerable
                .Range(0, _count)
                .Select(index => $$"""
                    {{alias}}.{{
                        Quote(from + index.ToString(CultureInfo.InvariantCulture))
                    }} AS {{
                        Quote(to + index.ToString(CultureInfo.InvariantCulture))
                    }}
                    """));

        private string Names(
            string alias,
            string prefix
        ) => string.Join(
            ", ",
            Enumerable
                .Range(0, _count)
                .Select(index => $$"""
                    {{
                        (alias.Length == 0
                            ? string.Empty
                            : $$"""{{alias}}.""")
                    }}{{
                        Quote(prefix + index.ToString(CultureInfo.InvariantCulture))
                    }}
                    """));

        private string Status(
            IEntityType header,
            string name,
            string condition
        )
        {
            var property = header.FindProperty(name) ?? throw Incomplete();
            var mapping = property.GetRelationalTypeMapping();
            GraphModelValidator.ValidateSelectedMapping(property, mapping);

            return $$"""
                CASE WHEN {{condition}} THEN {{mapping.GenerateSqlLiteral(true)}} ELSE
                 {{mapping.GenerateSqlLiteral(false)}} END AS {{Quote(property.GetColumnName())}}
                """;
        }

        private string Table(
            GraphSourceDescriptor source
        )
        {
            var table = source
                .Metadata
                .GetTableMappings()
                .Single()
                .Table;

            return _sql.DelimitIdentifier(table.Name, table.Schema);
        }

        private string Column(
            GraphSourceDescriptor source,
            GraphPropertyDescriptor property,
            string alias
        )
        {
            var table = source
                .Metadata
                .GetTableMappings()
                .Single()
                .Table;

            var name = property.Metadata.GetColumnName(StoreObjectIdentifier.Table(table.Name, table.Schema))
                ?? throw Incomplete();

            return $$"""{{alias}}.{{Quote(name)}}""";
        }

        private string Quote(
            string name
        ) => _sql.DelimitIdentifier(name);
    }
}
