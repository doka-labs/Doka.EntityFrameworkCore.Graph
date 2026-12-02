namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalSetTable
{
    /// <summary>Builds a unique native frontier and optionally excludes already discovered native tuples.</summary>
    internal override async ValueTask<long> CompactAsync(
        string source,
        string target,
        IReadOnlyList<string> identity,
        long maximum,
        CancellationToken cancellationToken,
        string? except = null,
        bool limitOrigins = false
    )
    {
        Require(source);
        var role = Require(target);
        _execution.Retain(maximum);
        _retained = checked(_retained + maximum);
        var parameters = ScopeParameters();
        parameters.Add(Parameter("base", "Sequence", role.Sequence));
        var keys = identity
            .Select(name => $$"""{{Quote("candidate")}}.{{Quote(name)}}""")
            .ToArray();

        var keySql = string.Join(", ", keys);
        var excluded = except is null
            ? ""
            : $$"""
             WHERE NOT EXISTS (SELECT 1 FROM ({{RelationSql(except)}}) AS {{Quote("known")}} WHERE {{
                 string.Join(
                     " AND ",
                     identity.Select(name =>
                         $$"""{{Quote("known")}}.{{Quote(name)}} = {{Quote("candidate")}}.{{Quote(name)}}"""))
             }})
            """;

        var originLimited = limitOrigins && except is not null;
        var from = originLimited
            ? GraphResultOriginLimit.From(
                RelationSql(source),
                RelationSql(except!),
                identity,
                Quote)
            : $$"""({{RelationSql(source)}}) AS {{Quote("candidate")}}""";

        excluded = originLimited
            ? GraphResultOriginLimit.Predicate(Quote)
            : excluded;

        var payload = CompleteColumns(identity);
        var sequence = $$"""ROW_NUMBER() OVER (ORDER BY {{keySql}}) + @{{_parameterPrefix}}base""";
        var selected = PrefixValues(sequence)
            .Concat(keys)
            .Concat(
                payload
                    .Skip(identity.Count)
                    .Select(column => column switch
                    {
                        "Direct" => originLimited switch
                        {
                            true => $$"""{{Quote("candidate")}}.{{Quote("Direct")}}""",
                            _ => $$"""MAX({{Quote("candidate")}}.{{Quote("Direct")}})""",
                        },
                        _ => "0",
                    }));

        long added = 0;
        await ExecuteChangedAsync(
                $$"""
                INSERT INTO {{target}}
                ({{string.Join(", ", PrefixColumns().Concat(payload).Select(Quote))}}) SELECT
                {{string.Join(", ", selected)}}
                FROM {{from}}{{excluded}}{{
                    (originLimited
                        ? ""
                        : $$""" GROUP BY {{keySql}}""")
                }}
                """,
                parameters,
                new GraphRelationalWorkspacePopulation(target, ScopePredicate(), maximum, role.Count, true),
                affected =>
                {
                    if (affected < 0
                        || affected > maximum)
                    {
                        throw new GraphQueryException(
                            GraphQueryFailureReason.QualificationUndetermined,
                            "The native distinct returned an impossible result count.");
                    }

                    added = affected;
                    role.Count = checked(role.Count + added);
                    role.Sequence = checked(role.Sequence + added);
                    _execution.Release(maximum - added);
                    _retained -= maximum - added;
                },
                cancellationToken)
            .ConfigureAwait(false);

        return added;
    }

    /// <inheritdoc />
    internal override async Task MergeDirectAsync(
        string source,
        string target,
        IReadOnlyList<string> identity,
        CancellationToken cancellationToken
    )
    {
        var candidates = Require(source);
        var role = Require(target);

        if (candidates.Count == 0
            || role.Count == 0)
        {
            return;
        }

        var match = string.Join(
            " AND ",
            identity.Select(column => $$"""
                {{Quote("candidate")}}.{{Quote(column)}} = {{target}}.{{Quote(column)}}
                """));

        var predicate = $$"""
            {{ScopePredicate()}} AND {{Quote("Direct")}} = 0
            AND EXISTS (SELECT 1
            FROM ({{RelationSql(source)}}) AS {{Quote("candidate")}}
            WHERE {{match}}
            AND {{Quote("candidate")}}.{{Quote("Direct")}} = 1)
            """;

        await ExecuteChangedAsync(
                $$"""UPDATE {{target}} SET {{Quote("Direct")}} = 1 WHERE {{predicate}}""",
                ScopeParameters(),
                new GraphRelationalWorkspacePopulation(target, predicate, role.Count, null, false),
                affected =>
                {
                    if (affected < 0
                        || affected > role.Count)
                    {
                        throw new GraphQueryException(
                            GraphQueryFailureReason.SessionChanged,
                            "The native direct merge changed an impossible number of visited rows.");
                    }
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    internal override async ValueTask<long> CopyAsync(
        string source,
        string target,
        IReadOnlyList<string> columns,
        long count,
        CancellationToken cancellationToken
    )
    {
        Require(source);
        var role = Require(target);
        _execution.Retain(count);
        _retained = checked(_retained + count);
        var parameters = ScopeParameters();
        parameters.Add(Parameter("base", "Sequence", role.Sequence));
        var payload = CompleteColumns(columns);
        var sequence = $$"""
            ROW_NUMBER() OVER (ORDER BY {{Quote("Sequence")}}) + @{{_parameterPrefix}}base
            """;

        var values = PrefixValues(sequence)
            .Concat(columns.Select(Quote))
            .Concat(
                payload
                    .Skip(columns.Count)
                    .Select(column => column == "Direct"
                        ? Quote("Direct")
                        : "0"));

        await ExecuteChangedAsync(
                $$"""
                INSERT INTO {{target}}
                ({{string.Join(", ", PrefixColumns().Concat(payload).Select(Quote))}}) SELECT
                {{string.Join(", ", values)}}
                FROM ({{RelationSql(source)}}) AS {{Quote("copy")}}
                """,
                parameters,
                new GraphRelationalWorkspacePopulation(target, ScopePredicate(), count, role.Count, true),
                affected =>
                {
                    if (affected != count)
                    {
                        throw new GraphQueryException(
                            GraphQueryFailureReason.SessionChanged,
                            "The owned result frontier changed before its native copy.");
                    }

                    role.Count = checked(role.Count + affected);
                    role.Sequence = checked(role.Sequence + affected);
                },
                cancellationToken)
            .ConfigureAwait(false);

        return count;
    }

    internal override async Task ClearAsync(
        string address,
        long count,
        CancellationToken cancellationToken
    )
    {
        var role = Require(address);
        var predicate = ScopePredicate();
        await ExecuteChangedAsync(
                $$"""DELETE FROM {{address}} WHERE {{predicate}}""",
                ScopeParameters(),
                new GraphRelationalWorkspacePopulation(address, predicate, count, role.Count, false),

                // WHY: The native affected-row count must match the expected effect.
                // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
                affected =>
                {
                    if (affected != count
                        || affected != role.Count)
                    {
                        throw new GraphQueryException(
                            GraphQueryFailureReason.SessionChanged,
                            "The actual result-role ownership changed before release.");
                    }

                    role.Count = 0;
                    role.Sequence = 0;
                    _execution.Release(count);
                    _retained -= count;
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task ClaimOwnerAsync(
        CancellationToken cancellationToken
    )
    {
        if (_ownerClaimed)
        {
            return;
        }

        var descriptor = _binding.Descriptor.Workset;
        var owner = descriptor.Model.FindEntityType(descriptor.OwnerEntityName)!;
        await _session
            .RequireReadViewAsync([owner], cancellationToken)
            .ConfigureAwait(false);

        var address = _sql.DelimitIdentifier(owner.GetTableName()!, owner.GetSchema());
        var columns = GraphColumns()
            .Prepend("OperationId");

        var values = new[] { $$"""@{{_parameterPrefix}}op""" }.Concat(GraphValues());
        _ownerUncertain = true;
        await ExecuteAsync(
                $$"""
                INSERT INTO {{address}} ({{string.Join(", ", columns.Select(Quote))}})
                VALUES ({{string.Join(", ", values)}})
                """,
                ScopeParameters(),

                // WHY: The native affected-row count must match the expected effect.
                // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
                affected =>
                {
                    if (affected != 1)
                    {
                        throw new InvalidOperationException(
                            "The installed result owner did not claim exactly one row.");
                    }

                    _ownerClaimed = true;
                    _ownerUncertain = false;
                },
                cancellationToken)
            .ConfigureAwait(false);
    }
}
