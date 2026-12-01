namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphSetTable
{
    internal override async ValueTask<long> CompactAsync(
        string source,
        string target,
        IReadOnlyList<string> identity,
        long maximumRows,
        CancellationToken cancellationToken,
        string? except = null,
        bool limitOrigins = false
    )
    {
        _ = RequireRole(source);
        var role = RequireRole(target);
        _ = checked(role.Sequence + maximumRows);
        Session.Execution.Retain(maximumRows);
        _retained += maximumRows;
        long actual = 0;
        var parameters = ScopeParameters();
        var position = _parameterPrefix + "base";
        parameters.Add(
            new MySqlGraphParameter(
                position,
                Metadata.FindProperty("Sequence")!.GetRelationalTypeMapping(),
                role.Sequence,
                false));

        await ExecuteExactAsync(
                CompactSql(source, target, identity, except, limitOrigins, position),
                parameters,
                affected =>
                {
                    if (affected < 0
                        || affected > maximumRows)
                    {
                        throw new InvalidOperationException("Native result distinct returned an impossible count.");
                    }

                    actual = affected;
                    role.Sequence = checked(role.Sequence + actual);
                    role.Count = checked(role.Count + actual);
                    Session.Execution.Release(maximumRows - actual);
                    _retained -= maximumRows - actual;
                },
                cancellationToken)
            .ConfigureAwait(false);

        return actual;
    }

    private string CompactSql(
        string source,
        string target,
        IReadOnlyList<string> identity,
        string? except,
        bool limitOrigins,
        string position
    )
    {
        var selected = identity
            .Select(name => $$"""{{Quote("candidate")}}.{{Quote(name)}}""")
            .ToArray();

        var selectedSql = string.Join(", ", selected);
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

        var sequence = $$"""ROW_NUMBER() OVER (ORDER BY {{selectedSql}}) + @{{position}}""";
        var payload = CompleteColumns(identity);
        var values = PrefixValues(sequence)
            .Concat(selected)
            .Concat(
                payload
                    .Skip(identity.Count)
                    .Select(column =>
                        column switch
                        {
                            "Direct" => originLimited switch
                            {
                                true => $$"""{{Quote("candidate")}}.{{Quote("Direct")}}""",
                                _ => $$"""MAX({{Quote("candidate")}}.{{Quote("Direct")}})""",
                            },
                            _ => "0",
                        }));

        return $$"""
            INSERT INTO {{target}} ({{
                string.Join(
                    ", ",
                    PrefixColumns()
                        .Concat(payload)
                        .Select(Quote))
            }}) SELECT {{string.Join(", ", values)}}
             FROM {{from}}{{excluded}}{{
                 (originLimited
                     ? ""
                     : $$""" GROUP BY {{selectedSql}}""")
             }}
            """;
    }

    /// <inheritdoc />
    internal override async Task MergeDirectAsync(
        string source,
        string target,
        IReadOnlyList<string> identity,
        CancellationToken cancellationToken
    )
    {
        var candidates = RequireRole(source);
        var role = RequireRole(target);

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

        await ExecuteExactAsync(
                $$"""
                UPDATE {{target}} SET {{Quote("Direct")}} = 1 WHERE {{ScopePredicate()}} AND
                 {{Quote("Direct")}} = 0 AND EXISTS (SELECT 1 FROM ({{RelationSql(source)}}) AS
                 {{Quote("candidate")}} WHERE {{match}} AND {{Quote("candidate")}}.{{Quote("Direct")}}
                 = 1)
                """,
                ScopeParameters(),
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
        _ = RequireRole(source);
        var role = RequireRole(target);
        _ = checked(role.Sequence + count);
        Session.Execution.Retain(count);
        _retained += count;
        var parameters = ScopeParameters();
        var position = _parameterPrefix + "base";
        parameters.Add(
            new MySqlGraphParameter(
                position,
                Metadata.FindProperty("Sequence")!.GetRelationalTypeMapping(),
                role.Sequence,
                false));

        var sequence = $$"""ROW_NUMBER() OVER (ORDER BY {{Quote("Sequence")}}) + @{{position}}""";
        var payload = CompleteColumns(columns);
        var values = PrefixValues(sequence)
            .Concat(columns.Select(Quote))
            .Concat(
                payload
                    .Skip(columns.Count)
                    .Select(column => column == "Direct"
                        ? Quote("Direct")
                        : "0"));

        await ExecuteExactAsync(
                $$"""
                INSERT INTO {{target}} ({{
                    string.Join(
                        ", ",
                        PrefixColumns()
                            .Concat(payload)
                            .Select(Quote))
                }}) SELECT {{string.Join(", ", values)}}
                 FROM ({{RelationSql(source)}}) AS {{Quote("copy")}}
                """,
                parameters,
                affected =>
                {
                    if (affected != count)
                    {
                        throw new GraphQueryException(
                            GraphQueryFailureReason.SessionChanged,
                            "The actual operation-result relation changed before native copy.");
                    }

                    role.Sequence = checked(role.Sequence + affected);
                    role.Count = checked(role.Count + affected);
                },
                cancellationToken)
            .ConfigureAwait(false);

        return count;
    }

    internal override async Task ClearAsync(
        string table,
        long count,
        CancellationToken cancellationToken
    )
    {
        var role = RequireRole(table);
        await ExecuteExactAsync(
                $$"""DELETE FROM {{table}} WHERE {{ScopePredicate()}}""",
                ScopeParameters(),

                // WHY: The native affected-row count must match the expected effect.
                // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
                affected =>
                {
                    if (affected != count
                        || affected != role.Count)
                    {
                        throw new GraphQueryException(
                            GraphQueryFailureReason.SessionChanged,
                            "The actual operation-result ownership changed before native release.");
                    }

                    role.Count = 0;
                    role.Sequence = 0;
                    Session.Execution.Release(count);
                    _retained -= count;
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task ClaimInstalledAsync(
        CancellationToken cancellationToken
    )
    {
        if (_ownerClaimed)
        {
            return;
        }

        var descriptor = Session.Descriptor.Workset;
        var owner = descriptor.Model.FindEntityType(descriptor.OwnerEntityName)!;
        await Session
            .RuntimeFacts
            .EnsureTransactionalAsync(
                Session,
                descriptor.InstalledResultEntities.Prepend(owner),
                cancellationToken)
            .ConfigureAwait(false);

        await MySqlGraphWorksetModelPolicy
            .ValidateInstalledResultSchemaAsync(Session, cancellationToken)
            .ConfigureAwait(false);

        _ownerAddress = Address(owner);
        Session.Execution.Retain(1);
        _ownerReserved = true;
        _ownerUncertain = true;
        var columns = s_ownerColumns
            .Concat(GraphColumns())
            .ToArray();

        var values = new[] { $$"""@{{_parameterPrefix}}op""" }.Concat(GraphValues());
        await ExecuteExactAsync(
                $$"""
                INSERT INTO {{_ownerAddress}} ({{string.Join(", ", columns.Select(Quote))}}) VALUES
                 ({{string.Join(", ", values)}})
                """,
                ScopeParameters(),

                // WHY: The native affected-row count must match the expected effect.
                // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
                affected =>
                {
                    if (affected != 1)
                    {
                        throw new InvalidOperationException("The installed result owner claim did not insert one row.");
                    }

                    _ownerClaimed = true;
                    _ownerUncertain = false;
                },
                cancellationToken)
            .ConfigureAwait(false);
    }
}
