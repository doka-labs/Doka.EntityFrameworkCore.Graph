namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphQueryPageBasis<TResult>
{
    /// <summary>Qualifies the actual scalar shape and preserves the reference when native copy is unproved.</summary>
    internal static async ValueTask<GraphQueryPageBasis<TResult>?> TryOpenAsync(
        GraphQueryRelation<TResult> relation,
        GraphQueryReadContext context,
        CancellationToken cancellationToken
    )
    {
        var platform = context.PageBasisPlatform;

        if (!CanOpen(platform, relation))
        {
            return null;
        }

        var copyDirect = platform.CanCopyDirect?.Invoke(relation.Raw) ?? true;
        var query = BasisQuery(relation, context, copyDirect, out var cellCount);

        DbCommand? prepared = null;
        GraphQueryPageBasis<TResult>? basis = null;
        GraphQueryPageBasis<TResult>? result = null;
        Exception? unqualified = null;
        Exception? failure = null;

        try
        {
            GraphRelationalInputProjectionLayout? layout = null;

            try
            {
                using var capture = new GraphRelationalInputProjectionCapture(platform.Context);
                prepared = query.CreateDbCommand();
                layout = capture.Require(cellCount);
            }
            catch (GraphQueryException rejected) when (
                rejected.Reason is GraphQueryFailureReason.UnsupportedCombination)
            {
                unqualified = rejected;
            }

            platform.Validate(cancellationToken);

            if (layout is not null
                && GraphResultBasisQualification.Inspect(
                    layout,
                    relation.RawOrder,
                    platform.NumericOrderOnly,
                    copyDirect)
                && (copyDirect
                    || (platform.CanRepeatHostRows is { } qualify
                        && await qualify(relation.Raw, cancellationToken)
                            .ConfigureAwait(false))))
            {
                basis = new GraphQueryPageBasis<TResult>(platform, layout, relation.RawOrder, copyDirect);

                if (await basis
                    .PopulateAsync(prepared!, cancellationToken)
                    .ConfigureAwait(false))
                {
                    result = basis;
                }
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(prepared, failure ?? unqualified)
            .ConfigureAwait(false);

        if (ReferenceEquals(failure, unqualified))
        {
            failure = null;
        }

        if (result is null
            || failure is not null)
        {
            failure = await GraphReadCleanup
                .CaptureAsync(basis, failure)
                .ConfigureAwait(false);

            result = null;
        }

        GraphReadCleanup.Throw(failure);

        if (result is not null)
        {
            var accepted = result;
            context.GetOrCreate(accepted, () => accepted);
        }

        return result;
    }

    private static bool CanOpen(
        [NotNullWhen(true)] GraphQueryPageBasisPlatform? platform,
        GraphQueryRelation<TResult> relation
    ) => platform is not null
        && relation.HasStableIdentity
        && relation.RawOrder.Count != 0
        && platform
            .Context
            .GetService<IRelationalTypeMappingSource>()
            .FindMapping(typeof(TResult)) is not null;

    /// <summary>
    /// Projects the result and its raw order keys as one tagged object row, bounded for direct copies.
    /// </summary>
    private static IQueryable<object?[]> BasisQuery(
        GraphQueryRelation<TResult> relation,
        GraphQueryReadContext context,
        bool copyDirect,
        out int cellCount
    )
    {
        var row = Expression.Parameter(relation.Raw.ElementType, "basisRow");
        List<Expression> cells =
        [
            GraphQueryExpression.Replace(relation.Selector.Body, relation.Selector.Parameters[0], row),
            .. relation.RawOrder.Select(term =>
                GraphQueryExpression.Replace(term.Key.Body, term.Key.Parameters[0], row)),
        ];

        var projection = Expression.Lambda(
            Expression.NewArrayInit(
                typeof(object),
                cells.Select(cell =>
                    Expression.Convert(cell, typeof(object)))),
            row);

        var query = GraphRelationalSourceQuery
            .Select<object?[]>(relation.Raw, projection)
            .TagWith(GraphRelationalInputProjection.Tag);

        if (copyDirect
            && context.Execution.RemainingRetainedRecords is { } remaining and >= 0 and < int.MaxValue)
        {
            query = query.Take((int)remaining + 1);
        }

        cellCount = cells.Count;

        return query;
    }

    private string Column(
        int physical
    ) => _platform.Sql.DelimitIdentifier(
        "p"
        + physical.ToString(CultureInfo.InvariantCulture));

    private string EmptySql(
        string source
    )
    {
        var alias = _platform.Sql.DelimitIdentifier("basisSource");
        var fields = _layout.PhysicalAliases.Select((name, index) => $$"""
            {{alias}}.{{_platform.Sql.DelimitIdentifier(name)}} AS {{Column(index)}}
            """);

        return $$"""
            SELECT {{string.Join(", ", fields)}}
            FROM (
            {{source}}
            ) AS {{alias}}
            WHERE 1 = 0
            """;
    }

    private string DirectCopySql(
        string source
    ) => $$"""
        INSERT INTO {{_address}}
        ({{ColumnList()}})
        {{source}}
        """;
}
