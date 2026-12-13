namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphSetTable
{
    /// <inheritdoc />
    internal override bool HasPairLookup(string address) => RequireRole(address).HasPairLookup;

    /// <inheritdoc />
    internal override async ValueTask<string?> TryCapturePairsAsync(
        GraphPairSnapshot snapshot,
        IReadOnlyList<string> pairs,
        string projection,
        CancellationToken cancellationToken
    )
    {
        if (_installed || !Session.RuntimeFacts.IsMariaDb || pairs is not ["O0", "K0"])
        {
            return null;
        }

        ObjectDisposedException.ThrowIf(_disposed, this);
        _context.Validate(cancellationToken);
        var fields = LookupFields(pairs);
        var keys = new[] { "K0" };
        var forward = await MySqlGraphWorksetModelPolicy
            .QualifyResultLookupAsync(Session, Metadata, pairs, cancellationToken)
            .ConfigureAwait(false);

        // WHY: Only the initial relation is traversed backward to discover affected origins.
        // Maintaining a second index on the final copy adds one unused entry per graph edge.
        var reverse = snapshot is GraphPairSnapshot.Initial
            && await MySqlGraphWorksetModelPolicy
                .QualifyResultLookupAsync(Session, Metadata, keys, cancellationToken)
                .ConfigureAwait(false);

        AddCoverKeys(fields, [pairs, keys], [forward, reverse]);

        // WHY: Both closure algorithms consume these rows as an unordered relation. Keeping only
        // native endpoints avoids sorting by ROW_NUMBER and duplicating both keys on every edge.
        var table = await _workspace.CreateRoleAsync(
                _producerRole + "_0", string.Join(", ", fields), cancellationToken)
            .ConfigureAwait(false);

        var columns = string.Join(", ", pairs.Select(Quote));
        var role = new Role { PairProjection = columns, HasPairLookup = forward };
        _roles.Add(table.Address, role);
        var sql = $"INSERT INTO {table.Address} ({columns}) {projection}";
        await ExecuteExactAsync(
                sql, ScopeParameters(), affected => AccountProjection(role, affected), cancellationToken)
            .ConfigureAwait(false);

        // WHY: Read each principal once. A missing endpoint or a forbidden loop disqualifies
        // this private copy. The ordered reference path retains diagnostic precedence and scope.
        var forbidden = Session.Descriptor.Rules.AllowSelfLoops ? string.Empty : " OR O0 = K0";
        var proof = $$"""
            SELECT NOT EXISTS (
                SELECT 1 FROM {{table.Address}} WHERE O0 IS NULL OR K0 IS NULL{{forbidden}}
            )
            """;

        return await ReadProofAsync(proof, cancellationToken).ConfigureAwait(false) ? table.Address : null;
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
        if (additional is MySqlGraphSetTable other && !ReferenceEquals(other, this))
        {
            parameters.AddRange(other.ScopeParameters());
        }

        if (second is MySqlGraphSetTable source
            && !ReferenceEquals(source, additional)
            && !ReferenceEquals(source, this))
        {
            parameters.AddRange(source.ScopeParameters());
        }

        var sql = ProjectionSql(target, columns, projection, role.Sequence, PrefixColumns(), PrefixValues,
            CompleteColumns(columns));

        long count = 0;
        await ExecuteExactAsync(
                sql,
                parameters,
                affected =>
                {
                    AccountProjection(role, affected);
                    count = affected;
                },
                cancellationToken)
            .ConfigureAwait(false);

        return count;
    }
}
