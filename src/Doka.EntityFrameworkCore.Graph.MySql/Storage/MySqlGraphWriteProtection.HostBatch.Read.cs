namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWriteProtection
{
    /// <summary>Verifies edge additions and captures their canonical endpoints from the same current read.</summary>
    internal sealed partial class HostBatch
    {
        internal const int EndpointLimit = 256;
        private readonly string _collation;
        private readonly string? _commonSource;
        private readonly IProperty _edgeGraph;
        private readonly string _edgeJoin;
        private readonly int[]? _edgeOrdinals;
        private readonly MySqlGraphMutationTable _edges;

        private readonly int _firstEdge;
        private readonly IProperty _from;
        private readonly string _graph;
        private readonly string _left;
        private readonly string _leftJoin;
        private readonly MySqlGraphWriteProtection _owner;
        private readonly IProperty[] _payload;
        private readonly GraphAdjacencySetPopulation? _population;
        private readonly string _removedJoin;
        private readonly int[] _removedOrdinals;
        private readonly string _right;
        private readonly string _rightJoin;
        private readonly IProperty _to;

        internal HostBatch(
            MySqlGraphWriteProtection owner,
            MySqlGraphMutationTable edges,
            MySqlGraphMutationTable nodes,
            IProperty edgeGraph,
            IProperty nodeGraph,
            IProperty from,
            IProperty to,
            IProperty key,
            string collation,
            string graph,
            string? commonSource,
            IProperty[] payload,
            GraphAdjacencySetPopulation? population,
            GraphHostMutationPlan plan,
            int firstEdge,
            int edgeCount,
            int[] removedOrdinals
        )
        {
            _removedOrdinals = removedOrdinals;
            HasNodes = edgeCount + removedOrdinals.Length != plan.Entries.Count;
            EdgeCount = edgeCount;
            _firstEdge = firstEdge;
            _edgeOrdinals = edgeCount != 0 && edgeCount != plan.Entries.Count
                ? InterleavedOrdinals(plan, firstEdge, edgeCount)
                : null;

            _population = population;
            _owner = owner;
            _edges = edges;
            _edgeGraph = edgeGraph;
            _from = from;
            _to = to;
            _payload = payload;
            _graph = graph;
            _commonSource = commonSource;
            _collation = owner
                .Frame
                .Lease
                .Context
                .GetService<ISqlGenerationHelper>()
                .DelimitIdentifier(collation);

            _left = nodes.Column(key, "f");
            _right = nodes.Column(key, "t");
            var domain = edges.Column(edgeGraph, "e");
            var source = edges.Column(from, "e");
            var target = edges.Column(to, "e");
            var start = commonSource is null
                ? "q.a"
                : "@common";

            _edgeJoin = $$"""
                JOIN {{edges.Address}} AS e
                    ON {{domain}} = @graph AND {{source}} = {{start}} AND {{target}} = q.b
                """;

            _removedJoin = $$"""
                JOIN {{edges.Address}} AS e
                    ON {{domain}} = @graph AND {{source}} = q.a AND {{target}} = q.b
                """;

            _leftJoin = $$"""
                LEFT JOIN {{nodes.Address}} AS f ON {{nodes.Column(nodeGraph, "f")}} = {{domain}}
                    AND {{_left}} = {{source}}
                """;

            _rightJoin = $$"""
                LEFT JOIN {{nodes.Address}} AS t ON {{nodes.Column(nodeGraph, "t")}} = {{domain}}
                    AND {{_right}} = {{target}}
                """;
        }

        /// <summary>Gets whether ordinary point proofs are required alongside the edge batches.</summary>
        internal bool HasNodes { get; }

        /// <summary>Gets the number of direct changes, excluding independent node effects.</summary>
        internal int EdgeCount { get; }

        /// <summary>Gets the number of removed edges that this batch reads before and after the save.</summary>
        internal int RemovedCount => _removedOrdinals.Length;

        /// <summary>Identifies edge rows after admission has proved one exact binding per entry.</summary>
        internal static bool IsEdge(
            GraphHostMutationPlan.EntrySnapshot entry
        ) => entry.AdjacencyBindings[0].Source.Kind is GraphSourceKind.Edge;

        private static int[]? InterleavedOrdinals(
            GraphHostMutationPlan plan,
            int firstEdge,
            int edgeCount
        )
        {
            // WHY: A single block of edges after a new group needs only an offset. Allocate a
            // permutation only when another principal actually interrupts the edge sequence.
            var next = firstEdge + 1;
            var end = firstEdge + edgeCount;

            while (next < end
                && IsAddedEdge(plan.Entries[next]))
            {
                next++;
            }

            if (next == end)
            {
                return null;
            }

            var ordinals = new int[edgeCount];
            var position = 0;

            for (var index = firstEdge; index < plan.Entries.Count; index++)
            {
                if (IsAddedEdge(plan.Entries[index]))
                {
                    ordinals[position++] = index;
                }
            }

            return ordinals;
        }

        private static bool IsAddedEdge(
            GraphHostMutationPlan.EntrySnapshot entry
        ) => entry.State is EntityState.Added && IsEdge(entry);

        private GraphHostMutationPlan.EntrySnapshot EdgeAt(
            GraphHostMutationPlan plan,
            int index
        ) => plan.Entries[_edgeOrdinals?[index] ?? _firstEdge + index];

        internal async Task<bool> VerifyAsync(
            GraphHostMutationPlan plan,
            GraphHostProofSaveAttempt attempt,
            (string Source, string Target)[] pairs,
            CancellationToken cancellationToken
        )
        {
            var facts = await _owner
                .Frame
                .GetRuntimeFactsAsync(cancellationToken)
                .ConfigureAwait(false);

            var width = (_commonSource is null
                    ? 2
                    : 1)
                + _payload.Length;

            // WHY: One shared source leaves room for twice as many targets under the same
            // endpoint parameter limit. Payload-bearing pages retain their original bound.
            var capacity = width == 1
                ? EndpointLimit
                : EndpointLimit / 2;

            var parameters = new List<MySqlGraphParameter>(2 + Math.Min(capacity, pairs.Length) * width);
            var complete = true;
            string? fullPage = null;
            var reusedSource = false;

            for (var start = 0; start < pairs.Length;)
            {
                _owner.Validate();
                var end = start + Math.Min(capacity, pairs.Length - start);

                // WHY: One locked principal spelling suffices for all identical source coordinates
                // in this save. Distinct spellings still go through their own native collation joins.
                var reuse = start != 0 && complete && _commonSource is not null;
                parameters.Clear();

                // WHY: The write mask and collation are fixed for the plan. Only full pages with
                // the same principal join share SQL. Rebind and validate every value on every page.
                var template = end - start == capacity && reuse == reusedSource
                    ? fullPage
                    : null;

                var sql = BuildPage(
                    plan,
                    attempt,
                    parameters,
                    start,
                    end,
                    reuse,
                    template,
                    facts.IsMariaDb);

                if (end - start == capacity)
                {
                    fullPage = sql;
                    reusedSource = reuse;
                }

                complete &= await VerifyPageAsync(
                        sql,
                        parameters,
                        pairs,
                        start,
                        end,
                        reuse,
                        cancellationToken)
                    .ConfigureAwait(false);

                start = end;
            }

            return complete;
        }

        private string BuildPage(
            GraphHostMutationPlan plan,
            GraphHostProofSaveAttempt attempt,
            List<MySqlGraphParameter> parameters,
            int start,
            int end,
            bool reuse,
            string? template,
            bool mariaDb
        )
        {
            var inputs = template is null
                ? new StringBuilder()
                : null;

            var checks = template is null
                ? new StringBuilder()
                : null;

            parameters.Add(new MySqlGraphParameter("graph", _edgeGraph.GetRelationalTypeMapping(), _graph, false));

            if (_commonSource is not null)
            {
                parameters.Add(
                    new MySqlGraphParameter("common", _from.GetRelationalTypeMapping(), _commonSource, false));
            }

            for (var index = start; index < end; index++)
            {
                var entry = EdgeAt(plan, index);
                var slot = (index - start).ToString(CultureInfo.InvariantCulture);

                if (entry.FinalValue(_edgeGraph, attempt) is not string domain
                    || domain != _graph
                    || entry.FinalValue(_from, attempt) is not string from
                    || entry.FinalValue(_to, attempt) is not string to
                    || (_commonSource is not null && _commonSource != from))
                {
                    throw Invariant("A batch addition left its admitted Host coordinates.");
                }

                if (index != start)
                {
                    inputs?.Append(", ");
                }

                // WHY: One native rowset avoids a separate query block for every edge. MySQL requires
                // a ROW constructor for each tuple; MariaDB expects the tuple itself.
                inputs
                    ?.Append(
                        mariaDb
                            ? "("
                            : "ROW(")
                    .Append(slot);

                if (_commonSource is null)
                {
                    parameters.Add(new MySqlGraphParameter("a" + slot, _from.GetRelationalTypeMapping(), from, false));
                    inputs?.Append(
                        CultureInfo.InvariantCulture,
                        $$""", CONVERT(@a{{slot}} USING utf8mb4) COLLATE {{_collation}}""");
                }

                parameters.Add(new MySqlGraphParameter("b" + slot, _to.GetRelationalTypeMapping(), to, false));
                inputs?.Append(
                    CultureInfo.InvariantCulture,
                    $$""", CONVERT(@b{{slot}} USING utf8mb4) COLLATE {{_collation}})""");

                if (_payload.Length == 0)
                {
                    continue;
                }

                AppendPayloadCheck(entry, attempt, parameters, checks, slot);
            }

            if (template is not null)
            {
                return template;
            }

            return PageSql(inputs, checks, reuse);
        }

        /// <summary>Binds the final payload of one edge and adds its equality check for the row slot.</summary>
        private void AppendPayloadCheck(
            GraphHostMutationPlan.EntrySnapshot entry,
            GraphHostProofSaveAttempt attempt,
            List<MySqlGraphParameter> parameters,
            StringBuilder? checks,
            string slot
        )
        {
            // WHY: Compare the original mapped parameters directly. Rowset type inference must
            // never change payload equality, especially for NULLs and nonbinary collations.
            checks
                ?.Append(" WHEN ")
                .Append(slot)
                .Append(" THEN ");

            foreach (var property in _payload)
            {
                var value = entry.FinalValue(property, attempt);
                var name = "p" + parameters.Count.ToString(CultureInfo.InvariantCulture);
                parameters.Add(
                    new MySqlGraphParameter(name, property.GetRelationalTypeMapping(), value, value is null));

                checks?.Append(
                    CultureInfo.InvariantCulture,
                    $$"""({{_edges.Column(property, "e")}} <=> @{{name}}) AND """);
            }

            checks?.Append('1');
        }

        private string PageSql(
            StringBuilder? inputs,
            StringBuilder? checks,
            bool reuse
        )
        {
            var where = checks is { Length: 0 }
                ? string.Empty
                : $$"""WHERE CASE q.i {{checks}} END""";

            return $$"""
                SELECT q.i, {{(reuse ? "NULL" : _left)}}, {{_right}}
                FROM (
                    WITH coords({{(_commonSource is null ? "i, a, b" : "i, b")}}) AS (VALUES {{inputs}})
                    SELECT * FROM coords
                ) AS q
                {{_edgeJoin}}
                {{(reuse ? string.Empty : _leftJoin)}}
                {{_rightJoin}}
                {{where}}
                ORDER BY q.i FOR UPDATE
                """;
        }

        /// <summary>Reads both old principal spellings under the original protected physical scope.</summary>
        internal Task<bool> CaptureRemovalAsync(
            GraphHostMutationPlan.EntrySnapshot entry,
            (string Source, string Target)[] pairs,
            CancellationToken cancellationToken
        )
        {
            // WHY: The outer join leaves a missing original or principal to the ordinary point
            // diagnostics. The independent physical effect reader still verifies absence after Save.
            var sql = $$"""
                SELECT q.i, {{_left}}, {{_right}}
                FROM (SELECT 0 AS i, CONVERT(@target USING utf8mb4) COLLATE {{_collation}} AS b) AS q
                LEFT {{_edgeJoin}}
                {{_leftJoin}}
                {{_rightJoin}}
                FOR UPDATE
                """;

            List<MySqlGraphParameter> parameters =
            [
                new("graph", _edgeGraph.GetRelationalTypeMapping(), _graph, false),
                new("common", _from.GetRelationalTypeMapping(), _commonSource, false),
                new("target", _to.GetRelationalTypeMapping(), entry.Value(_to, original: true), false),
            ];

            return VerifyPageAsync(
                sql,
                parameters,
                pairs,
                0,
                1,
                false,
                cancellationToken);
        }

        private async Task<bool> VerifyPageAsync(
            string sql,
            List<MySqlGraphParameter> parameters,
            (string Source, string Target)[] pairs,
            int start,
            int end,
            bool reuse,
            CancellationToken cancellationToken
        )
        {
            var frame = _owner.Frame;
            using var observation = frame.BeginNativeScalarObservation(cancellationToken);
            RelationalDataReader? reader = null;
            Exception? failure = null;
            var complete = true;

            try
            {
                var dispatched = await MySqlGraphCommand
                    .ReadProtectionAsync(frame.Lease, frame.Execution, sql, parameters, cancellationToken)
                    .ConfigureAwait(false);

                reader = dispatched.Reader;
                var native = dispatched.NativeReader ?? throw Invariant("A Host batch has no native producer.");

                for (var index = start; index < end; index++)
                {
                    if (!await native
                            .ReadAsync(cancellationToken)
                            .ConfigureAwait(false)
                        || native.GetInt32(0) != index - start)
                    {
                        throw Invariant("The actual Host save did not persist its closed selected mapped effect.");
                    }

                    frame.Execution.AcquireTransition();

                    if ((!reuse && native.IsDBNull(1))
                        || native.IsDBNull(2))
                    {
                        complete = false;
                        continue;
                    }

                    pairs[index] = (reuse
                        ? pairs[0].Source
                        : native.GetString(1), native.GetString(2));
                }

                if (await native
                        .ReadAsync(cancellationToken)
                        .ConfigureAwait(false)
                    || await native
                        .NextResultAsync(cancellationToken)
                        .ConfigureAwait(false))
                {
                    throw Invariant("A Host input ordinal must identify exactly one physical row.");
                }
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            failure = await MySqlGraphMutationCleanup
                .DisposeAsync(frame.Boundary, reader, failure)
                .ConfigureAwait(false);

            GraphReadCleanup.Throw(failure);
            observation.RequireScalarCurrent(frame, cancellationToken);
            _owner.Validate();

            return complete;
        }
    }
}
