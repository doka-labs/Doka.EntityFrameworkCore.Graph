namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphSetTable
{
    internal bool InlineSnapshot { private get; set; }

    /// <inheritdoc />
    internal override bool HasPairLookup(
        string address
    ) => RequireRole(address)
        .HasPairLookup;

    /// <inheritdoc />
    internal override string SnapshotJoin(
        string address,
        bool reverse = false
    )
    {
        var role = RequireRole(address);

        // WHY: Driving recursion from a large original instead of the affected frontier
        // repeats the full scan for every round. Only pin the order with a usable prefix.
        return (reverse
            ? role.HasReversePrefix
            : role.HasForwardPrefix)
            ? "STRAIGHT_JOIN"
            : "JOIN";
    }

    /// <inheritdoc />
    internal override string ComparisonSql(
        string address
    ) => RequireRole(address)
            .ComparisonPairs
        ?? RelationSql(address);

    /// <inheritdoc />
    internal override async ValueTask<string?> TryCapturePairsAsync(
        GraphPairSnapshot snapshot,
        GraphSourceDescriptor node,
        GraphSourceDescriptor edge,
        GraphTraversalDirection direction,
        IReadOnlyList<string> pairs,
        string projection,
        CancellationToken cancellationToken
    )
    {
        if (_installed || pairs is not ["O0", "K0"])
        {
            return null;
        }

        ObjectDisposedException.ThrowIf(_disposed, this);
        _context.Validate(cancellationToken);
        var forbidden = Session.Descriptor.Rules.AllowSelfLoops
            ? string.Empty
            : " OR O0 = K0";

        if (snapshot is GraphPairSnapshot.Final)
        {
            return await CaptureCurrentAsync(node, edge, direction, projection, forbidden, cancellationToken)
                .ConfigureAwait(false);
        }

        return await CaptureInitialAsync(
                node,
                edge,
                direction,
                pairs,
                projection,
                forbidden,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async ValueTask<string?> CaptureCurrentAsync(
        GraphSourceDescriptor node,
        GraphSourceDescriptor edge,
        GraphTraversalDirection direction,
        string projection,
        string forbidden,
        CancellationToken cancellationToken
    )
    {
        // WHY: The callback is over and both physical ranges remain protected. A current
        // read of the complete final projection can replace a second copy, even with an
        // older RepeatableRead view. Keep the locking clause inside every derived table.
        var current = $"{projection} LOCK IN SHARE MODE";
        var validation = $$"""
            SELECT NOT EXISTS (
                SELECT 1 FROM ({{current}}) AS dg_final WHERE O0 IS NULL OR K0 IS NULL{{forbidden}}
            )
            """;

        if (!await ReadProofAsync(validation, cancellationToken)
            .ConfigureAwait(false))
        {
            return null;
        }

        // WHY: Native equality of the validated foreign keys suffices for comparison.
        // Walks must still use the principal spelling from the canonical projection.
        var comparison = GraphRelationalFactLayout.ComparisonProjection(this, node, edge, direction);
        var opposite = direction is GraphTraversalDirection.Forward
            ? edge.TargetKey!
            : edge.SourceKey!;

        var prefix = edge.Metadata.FindPrimaryKey()!.Properties[^1] == opposite.Properties[0].Metadata;
        var hint = prefix
            ? MySqlGraphWriterSourceQuery.IndexHintSql(Quote("PRIMARY"), forceIndex: true)
            : null;

        // WHY: The locked outer-join check above proved every principal exists. Inner joins
        // can now propagate frontier equality without ever publishing an edge alias.
        // WHY: Pin both principal joins too. Otherwise a merged derived table can scan
        // every target in the graph for each frontier row before it probes the edge.
        var walk = GraphRelationalFactLayout.Projection(
            this,
            node,
            edge,
            direction,
            false,
            edgeHint: hint,
            principalJoin: prefix
                ? "STRAIGHT_JOIN"
                : "JOIN");

        var address = _producerRole + "_final";
        _roles.Add(
            address,
            new Role
            {
                CurrentPairs = $"{walk} LOCK IN SHARE MODE",
                ComparisonPairs = $"{comparison} LOCK IN SHARE MODE",
                HasForwardPrefix = prefix,

                // WHY: MySQL cannot reopen the initial temporary role in two anti-joins.
                // Its grouped comparison reads each side once. Parallel edges have no index over
                // the endpoint pair, so probing the live edges would scan them for every copied pair.
                HasPairLookup = Session.RuntimeFacts.IsMariaDb && !Session.Descriptor.IsMultigraph,
            });

        return address;
    }

    private async ValueTask<string?> CaptureInitialAsync(
        GraphSourceDescriptor node,
        GraphSourceDescriptor edge,
        GraphTraversalDirection direction,
        IReadOnlyList<string> pairs,
        string projection,
        string forbidden,
        CancellationToken cancellationToken
    )
    {
        var keys = new[] { "K0" };
        var forward = await MySqlGraphWorksetModelPolicy
            .QualifyResultLookupAsync(Session, Metadata, pairs, cancellationToken)
            .ConfigureAwait(false);

        // WHY: The reverse frontier discovers every predecessor from the initial facts.
        var reverse = await MySqlGraphWorksetModelPolicy
            .QualifyResultLookupAsync(Session, Metadata, keys, cancellationToken)
            .ConfigureAwait(false);

        var fields = LookupFields(pairs, clustered: forward);
        var columns = string.Join(", ", pairs.Select(Quote));
        var inserted = columns;
        var invalid = "O0 IS NULL OR K0 IS NULL";
        if (forward)
        {
            // WHY: The full scoped pair is already unique under the original primary key, except
            // for parallel edges, which share one endpoint pair and are merged by the projection.
            // Cluster the copy by that pair instead of writing a hidden row ID and another
            // complete index. A separate marker preserves the missing-endpoint diagnostic.
            fields.Add("`Broken` TINYINT NOT NULL");
            fields.Add($"PRIMARY KEY ({columns})");
            projection = GraphRelationalFactLayout.CheckedPairProjection(
                this,
                node,
                edge,
                direction,
                distinct: Session.Descriptor.IsMultigraph);

            inserted += ", `Broken`";
            invalid = "`Broken` = 1";
        }

        AddCoverKeys(fields, [pairs, keys], [false, reverse]);

        // WHY: Both closure algorithms consume these rows as an unordered relation. Keeping only
        // native endpoints avoids sorting by ROW_NUMBER and duplicating both keys on every edge.
        var table = await _workspace
            .CreateRoleAsync(_producerRole + "_0", string.Join(", ", fields), cancellationToken)
            .ConfigureAwait(false);

        var role = new Role
        {
            PairProjection = columns,
            HasPairLookup = forward,
            HasForwardPrefix = forward,
            HasReversePrefix = reverse,
        };

        _roles.Add(table.Address, role);
        var sql = $"INSERT INTO {table.Address} ({inserted}) {projection} LOCK IN SHARE MODE";
        return await ValidateInitialAsync(role, table.Address, sql, invalid, forbidden, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<string?> ValidateInitialAsync(
        Role role,
        string address,
        string sql,
        string invalid,
        string forbidden,
        CancellationToken cancellationToken
    )
    {
        if (Session.RuntimeFacts.IsMariaDb
            && Session.MutationOwner is
            {
                Execution:
                {
                    Observations: null,
                    RemainingTransitions: null,
                    RemainingRetainedRecords: null,
                    HasElapsedTimeLimit: false,
                },
            } frame)
        {
            // WHY: This is a private copy. Check its native diagnostics before any further
            // statement, and check its integrity in the same trip without consulting live rows.
            var statement = $"""
                BEGIN NOT ATOMIC
                    DECLARE dg_rows BIGINT;
                    DECLARE dg_warnings BIGINT;
                    {sql};
                    SET dg_rows = ROW_COUNT(), dg_warnings = @@warning_count;
                    SELECT IF(dg_warnings = 0, dg_rows, -1), NOT EXISTS (
                        SELECT 1 FROM {address} WHERE {invalid}{forbidden}
                    );
                END
                """;

            var receipt = await MySqlGraphNativeReceipt
                .ReadAsync(
                    frame,
                    statement,
                    static row => (Count: row.GetInt64(0), Valid: row.GetBoolean(1)),
                    ScopeParameters(),
                    2,
                    false,
                    cancellationToken)
                .ConfigureAwait(false);

            _context.Validate(cancellationToken);
            AccountProjection(role, receipt.Count);

            return receipt.Valid
                ? address
                : null;
        }

        await ExecuteExactAsync(
                sql,
                ScopeParameters(),
                affected => AccountProjection(role, affected),
                cancellationToken)
            .ConfigureAwait(false);

        // WHY: Read each principal once. A missing endpoint or a forbidden loop disqualifies
        // this private copy. The ordered reference path retains diagnostic precedence and scope.
        var proof = $$"""
            SELECT NOT EXISTS (
                SELECT 1 FROM {{address}} WHERE {{invalid}}{{forbidden}}
            )
            """;

        return await ReadProofAsync(proof, cancellationToken)
            .ConfigureAwait(false)
            ? address
            : null;
    }

    private void AccountProjection(
        Role role,
        long affected
    )
    {
        if (affected < 0)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The native projection returned an unknown row count.");
        }

        Session.Execution.Retain(affected);
        _retained = checked(_retained + affected);
        role.Sequence = checked(role.Sequence + affected);
        role.Count = checked(role.Count + affected);
    }

    internal override async ValueTask<long> AppendSelectAsync(
        string target,
        IReadOnlyList<string> columns,
        string projection,
        CancellationToken cancellationToken,
        GraphRelationalSetStorage? additional = null,
        GraphRelationalSetStorage? second = null
    )
    {
        var role = RequireRole(target);
        var parameters = ScopeParameters();
        if (additional is MySqlGraphSetTable other
            && !ReferenceEquals(other, this))
        {
            parameters.AddRange(other.ScopeParameters());
        }

        if (second is MySqlGraphSetTable source
            && !ReferenceEquals(source, additional)
            && !ReferenceEquals(source, this))
        {
            parameters.AddRange(source.ScopeParameters());
        }

        var sql = ProjectionSql(
            target,
            columns,
            projection,
            role.Sequence,
            PrefixColumns(),
            PrefixValues,
            CompleteColumns(columns));

        var recursion = Session.RuntimeFacts.IsMariaDb
            && projection.StartsWith("WITH RECURSIVE", StringComparison.Ordinal)
                ? MySqlGraphExactSort.UnlimitedRecursion
                : null;

        if (InlineSnapshot
            && role.Sequence == 0
            && columns is ["O0", "K0", "EffectKind"]
            && Session.MutationOwner is { } frame)
        {
            // WHY: Only a completed paired snapshot can prove both directions at once.
            // Preserve the temporary relation for subsequent native filtering and projection.
            var statement = $"""
                BEGIN NOT ATOMIC
                    DECLARE dg_rows BIGINT;
                    DECLARE dg_warnings BIGINT;
                    {sql};
                    SET dg_rows = ROW_COUNT(), dg_warnings = @@warning_count;
                    SELECT IF(dg_warnings = 0, dg_rows, -1), 2;
                    IF dg_warnings = 0 AND dg_rows BETWEEN 1 AND {MySqlGraphPairProjection.InlineLimit} THEN
                        SELECT O0, K0, EffectKind FROM {target} ORDER BY `Sequence`;
                    END IF;
                END
                """;

            _context.Validate(cancellationToken);
            var receipt = await MySqlGraphNativeReceipt
                    .ReadProjectionAsync(
                        frame,
                        MySqlGraphExactSort.Apply(statement, mariaDb: true, recursion),
                        parameters,
                        true,
                        cancellationToken)
                    .ConfigureAwait(false)
                ?? throw new InvalidOperationException("The snapshot has no projection receipt.");

            _context.Validate(cancellationToken);
            AccountProjection(role, receipt.Count);
            PairProjectionReceipt = receipt;
            NoAdditions = receipt.Count == 0;
            NoRemovals = NoAdditions;

            return receipt.Count;
        }

        long count = 0;
        await ExecuteExactAsync(
                sql,
                parameters,
                affected =>
                {
                    AccountProjection(role, affected);
                    count = affected;
                },
                cancellationToken,
                setting: recursion)
            .ConfigureAwait(false);

        return count;
    }
}
