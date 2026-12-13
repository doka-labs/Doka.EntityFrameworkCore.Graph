namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalSetTable
{
    internal override async ValueTask<long> AppendSelectAsync(
        string target,
        IReadOnlyList<string> columns,
        string projection,
        CancellationToken cancellationToken,
        GraphRelationalSetStorage? additional = null,
        GraphRelationalSetStorage? second = null
    )
    {
        var role = Require(target);
        var parameters = ScopeParameters();
        if (additional is GraphRelationalSetTable other
            && !ReferenceEquals(other, this))
        {
            parameters.AddRange(other.ScopeParameters());
        }

        if (second is GraphRelationalSetTable source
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

        long count = 0;
        await ExecuteChangedAsync(
                sql,
                parameters,
                new GraphRelationalWorkspacePopulation(target, ScopePredicate(), long.MaxValue, role.Count, true),
                affected =>
                {
                    if (affected < 0)
                    {
                        throw new GraphQueryException(
                            GraphQueryFailureReason.QualificationUndetermined,
                            "The native projection returned an unknown row count.");
                    }

                    _execution.Retain(affected);
                    _retained = checked(_retained + affected);
                    role.Sequence = checked(role.Sequence + affected);
                    role.Count = checked(role.Count + affected);
                    count = affected;
                },
                cancellationToken)
            .ConfigureAwait(false);

        return count;
    }
}
