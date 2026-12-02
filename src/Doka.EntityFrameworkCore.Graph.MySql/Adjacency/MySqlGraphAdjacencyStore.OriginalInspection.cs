namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphAdjacencyStore
{
    /// <summary>Binds one read-only original inspection row for a bounded native UNION batch.</summary>
    internal static string BindOriginalInspectionSql(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        ulong generation,
        MySqlGraphWriteProtection.CurrentPage page,
        object?[] row,
        int ordinal,
        List<MySqlGraphParameter> parameters,
        MySqlGraphMutationScope.NativeObservation observation
    )
    {
        page.RequireRow(scope, row);
        var protection = scope.Protection;
        protection.GenerationState.RequireGeneration(generation);
        Validate(protection, page.Source, page.Root);
        var stored = protection.BindStoredOriginalSql(page, row, parameters, observation);
        var structure = protection.BindStoredStructure(page.Source, page.Root, row, stored, parameters);
        var inspection = new OriginalInspection(scope, generation, page, row, parameters, stored);
        var expectedKind = $$"""
            (CASE WHEN {{structure.Directed}} THEN {{
                ((byte)EdgeKind.Directed).ToString(CultureInfo.InvariantCulture)
            }} ELSE {{
                ((byte)EdgeKind.Undirected).ToString(CultureInfo.InvariantCulture)
            }} END)
            """;

        var arcs = inspection.ArcCounts(expectedKind);
        var owners = inspection.OwnerCounts(expectedKind);
        var maps = inspection.MapCounts();

        return $$"""
            SELECT {{
                ordinal.ToString(CultureInfo.InvariantCulture)
            }}, {{structure.Self}}, {{structure.Directed}}, {{structure.Undirected}}, {{arcs.Count}},
             {{arcs.Zero}}, {{arcs.One}}, {{arcs.Bad}}, {{owners.Count}}, {{owners.Bad}}, {{maps.Count}},
             {{maps.Positive}} FROM {{string.Join(" CROSS JOIN ", stored.Tables)}} WHERE
             {{string.Join(" AND ", stored.Predicates)}} LOCK IN SHARE MODE
            """;
    }

    /// <summary>Holds one original inspection row's bound state while its count subqueries are composed.</summary>
    private readonly struct OriginalInspection
    {
        private readonly GraphAdjacencyDescriptor _adjacency;
        private readonly ulong _generation;
        private readonly bool _named;
        private readonly MySqlGraphWriteProtection.CurrentPage _page;
        private readonly List<MySqlGraphParameter> _parameters;
        private readonly MySqlGraphWriteProtection _protection;
        private readonly object?[] _row;
        private readonly MySqlGraphWriteProtection.MaintenanceScope _scope;
        private readonly MySqlGraphWriteProtection.StoredOriginalSql _stored;

        internal OriginalInspection(
            MySqlGraphWriteProtection.MaintenanceScope scope,
            ulong generation,
            MySqlGraphWriteProtection.CurrentPage page,
            object?[] row,
            List<MySqlGraphParameter> parameters,
            MySqlGraphWriteProtection.StoredOriginalSql stored
        )
        {
            _scope = scope;
            _generation = generation;
            _page = page;
            _row = row;
            _parameters = parameters;
            _stored = stored;
            _protection = scope.Protection;
            _adjacency = _protection.Descriptor.Adjacency!;
            _named = _protection.Descriptor.IsMultigraph;
        }

        internal (string Count, string Zero, string One, string Bad) ArcCounts(
            string expectedKind
        )
        {
            var arc = _protection.Table(
                _named
                    ? GraphAdjacencyTableRole.MultiArc
                    : GraphAdjacencyTableRole.SimpleArc);

            var stored = _stored;
            var arcIdentity = Identity(arc, "arc");
            var matchingEndpoints = $$"""
                (CASE WHEN {{
                    arc.Column(arc.Property("Orientation"), "arc")
                }} = 0 THEN ({{
                    MatchesEndpoint(_protection, _adjacency, arc, stored, GraphAdjacencyEndpointSide.From, stored.From)
                }} AND {{
                    MatchesEndpoint(_protection, _adjacency, arc, stored, GraphAdjacencyEndpointSide.To, stored.To)
                }}) ELSE ({{
                    MatchesEndpoint(_protection, _adjacency, arc, stored, GraphAdjacencyEndpointSide.From, stored.To)
                }} AND {{
                    MatchesEndpoint(_protection, _adjacency, arc, stored, GraphAdjacencyEndpointSide.To, stored.From)
                }}) END)
                """;

            var arcFrom = $$""" FROM {{arc.Address}} AS `arc` WHERE {{arcIdentity}}""";
            var arcCount = $$"""(SELECT COUNT(*){{arcFrom}} LOCK IN SHARE MODE)""";
            var zeroCount = $$"""
                (SELECT COUNT(*){{arcFrom}} AND {{
                    arc.Column(arc.Property("Orientation"), "arc")
                }} = 0 LOCK IN SHARE MODE)
                """;

            var oneCount = $$"""
                (SELECT COUNT(*){{arcFrom}} AND {{
                    arc.Column(arc.Property("Orientation"), "arc")
                }} = 1 LOCK IN SHARE MODE)
                """;

            var badArcs = $$"""
                (SELECT COUNT(*){{arcFrom}} AND (NOT {{matchingEndpoints}}
                 OR {{arc.Column(arc.Property("Kind"), "arc")}} <> {{expectedKind}}) LOCK IN SHARE MODE)
                """;

            return (arcCount, zeroCount, oneCount, badArcs);
        }

        internal (string Count, string Bad) OwnerCounts(
            string expectedKind
        )
        {
            if (!_named)
            {
                return ("0", "0");
            }

            var owner = _protection.Table(GraphAdjacencyTableRole.MultiOwner);
            var ownerFrom = $$""" FROM {{owner.Address}} AS `owner` WHERE {{Identity(owner, "owner")}}""";
            var ownerCount = $$"""(SELECT COUNT(*){{ownerFrom}} LOCK IN SHARE MODE)""";
            var badOwners = $$"""
                (SELECT COUNT(*){{ownerFrom}} AND (NOT ({{MatchesOriginal(owner, "owner")}}) OR {{
                    owner.Column(owner.Property("Kind"), "owner")
                }} <>
                 {{expectedKind}}) LOCK IN SHARE MODE)
                """;

            return (ownerCount, badOwners);
        }

        internal (string Count, string Positive) MapCounts()
        {
            if (!Has(_adjacency, GraphAdjacencyTableRole.CompactOriginal))
            {
                return ("1", "1");
            }

            var address = MySqlGraphCompactReferences.BindCurrentOriginalAddress(_scope, _generation, _page, _row);
            var mapFrom = $$"""
                 FROM {{address.Table.Address}} AS `originalMap` WHERE
                 {{address.Match(_parameters, "originalMap")}}
                """;

            var mapCount = $$"""(SELECT COUNT(*){{mapFrom}} LOCK IN SHARE MODE)""";
            var positiveMapCount = $$"""
                (SELECT COUNT(*){{mapFrom}} AND {{
                    address.Table.Column(address.Table.Property("Original"), "originalMap")
                }} > 0 LOCK IN SHARE MODE)
                """;

            return (mapCount, positiveMapCount);
        }

        private string Identity(
            MySqlGraphMutationTable table,
            string alias
        )
        {
            var identity = Scope(_protection, table, _generation);

            if (_named)
            {
                Logical(identity, table, _page.Source, _page.Root, _row);
            }

            var result = table.Match(identity, _parameters, alias);

            return _named
                ? result
                : $$"""{{result}} AND {{MatchesOriginal(table, alias)}}""";
        }

        private string MatchesOriginal(
            MySqlGraphMutationTable table,
            string alias
        )
        {
            if (Has(_adjacency, GraphAdjacencyTableRole.CompactOriginal))
            {
                var address = MySqlGraphCompactReferences.BindCurrentOriginalAddress(_scope, _generation, _page, _row);

                return $$"""
                    EXISTS (SELECT 1 FROM {{address.Table.Address}} AS `originalMap` WHERE
                     {{address.Match(_parameters, "originalMap")}} AND {{
                         address.Table.Column(address.Table.Property("Original"), "originalMap")
                     }} = {{
                         table.Column(table.Property("Original"), alias)
                     }} LOCK IN SHARE MODE)
                    """;
            }

            var decoder = table.RequireOriginalWitness(_page, _row);
            var equality = new string[decoder.WitnessTuple.Count];

            for (var index = 0; index < equality.Length; index++)
            {
                equality[index] = $$"""
                    ({{
                        table.Column(decoder.WitnessTuple[index].Metadata, alias)
                    }} <=> {{
                        _stored.OriginalTable.Column(decoder.ScopedPrincipalTuple[index].Metadata, "original")
                    }})
                    """;
            }

            return string.Join(" AND ", equality);
        }
    }
}
