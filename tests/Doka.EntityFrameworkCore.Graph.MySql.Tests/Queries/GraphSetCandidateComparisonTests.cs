namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>
/// Reports matched native set executions and all actual logical retained copies without performance gates.
/// </summary>
public sealed partial class GraphSetCandidateComparisonTests
{
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphSetCandidateComparisonTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    public static IEnumerable<TheoryDataRow<string, string, bool, bool>> Cases()
    {
        var selectedTargets = MariaDbTarget.Selected();

        // WHY: Preserve catalog order when generating each selected native target's test cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
        {
            var target = selectedTargets[targetIndex];
            foreach (var shape in new[] { "cycle", "converging" })
            {
                yield return new TheoryDataRow<string, string, bool, bool>(target.Alias, shape, false, false);
                yield return new TheoryDataRow<string, string, bool, bool>(target.Alias, shape, true, false);
                yield return new TheoryDataRow<string, string, bool, bool>(target.Alias, shape, true, true);
            }
        }
    }

    private static async Task<ReadFacts<long>> ReadListAsync(
        GraphQuery<long> query,
        CancellationToken cancellationToken
    )
    {
        var context = new GraphQueryReadContext(query.Plan.Options, cancellationToken);
        List<long> values = [];
        long retained = 0;
        Exception? failure = null;

        try
        {
            GraphQueryQualification.EnsureExecutable(query.Plan.InspectSupport(SetQueryOperation.List));
            var relation = await query.OpenAsync(context, cancellationToken);

            await foreach (var value in relation
                .Query
                .AsAsyncEnumerable()
                .WithCancellation(cancellationToken))
            {
                context.Execution.Retain(1);
                retained++;
                values.Add(value);
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = GraphReadCleanup.Release(context.Execution, retained, failure);
        failure = await GraphReadCleanup.CaptureAsync(context, failure);
        GraphReadCleanup.Throw(failure);

        return new ReadFacts<long>(
            values,
            values.Count,
            context.Execution.PeakRetainedRecords,
            context.Execution.RetainedRecords,
            false,
            false);
    }

    private static async Task<ReadFacts<T>> ReadPageAsync<T>(
        GraphQuery<T> query,
        bool candidate,
        CancellationToken cancellationToken
    )
    {
        var context = new GraphQueryReadContext(query.Plan.Options, cancellationToken, SetQueryOperation.Page);
        List<T> values = [];
        var request = new GraphPageRequest.Offset(0, 4, true);
        long retained = 0;
        long count = 0;
        var copied = false;
        var indexed = false;
        object? qualification = null;
        Exception? failure = null;

        try
        {
            GraphQueryQualification.EnsureExecutable(query.Plan.InspectSupport(SetQueryOperation.Page));
            var relation = await query.OpenAsync(context, cancellationToken);
            var basis = candidate
                ? await GraphQueryPageBasis<T>.TryOpenAsync(relation, context, cancellationToken)
                : null;

            copied = basis is not null;
            indexed = basis?.HasOrderIndex ?? false;

            if (candidate && basis is null)
            {
                qualification = DescribeBasisShape(relation, context);
            }

            count = basis?.Count ?? await relation.Query.LongCountAsync(cancellationToken);
            var selected = GraphPagingQuery.Apply(
                relation.Raw,
                relation.RawOrder,
                request,
                null,
                context.SupportsLongPageOffsets);

            var rows = basis is not null
                ? basis.ReadAsync(request, null, cancellationToken)
                : relation.ReadPageRowsAsync(selected, relation.RawOrder, cancellationToken);

            await foreach (var row in rows.WithCancellation(cancellationToken))
            {
                context.Execution.Retain(1);
                retained++;
                values.Add(row.Item);
            }

            // WHY: Public paging also retains one independent boundary snapshot per selected row.
            context.Execution.Retain(values.Count);
            retained += values.Count;
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = GraphReadCleanup.Release(context.Execution, retained, failure);
        failure = await GraphReadCleanup.CaptureAsync(context, failure);
        GraphReadCleanup.Throw(failure);

        return new ReadFacts<T>(
            values,
            count,
            context.Execution.PeakRetainedRecords,
            context.Execution.RetainedRecords,
            copied,
            indexed,
            qualification);
    }

    private static object DescribeBasisShape<T>(
        GraphQueryRelation<T> relation,
        GraphQueryReadContext context
    )
    {
        using var command = CreateBasisCommand(relation, context, out var layout);

        return new
        {
            layout.TotalNativeProjection,
            layout.StableNativeValues,
            layout.RepeatableNativeEvaluation,
            Sql = command.CommandText,
            Mappings = layout.Mappings.Select(mapping => new
            {
                mapping.StoreType,
                ClrType = mapping.ClrType.FullName,
                Converter = mapping.Converter?.GetType()
                    .FullName,
                Snapshot = mapping.Comparer.SnapshotExpression.ToString(),
            }),
        };
    }

    internal static DbCommand CreateBasisCommand<T>(
        GraphQueryRelation<T> relation,
        GraphQueryReadContext context,
        out GraphRelationalInputProjectionLayout layout
    )
    {
        var platform = context.PageBasisPlatform!;
        var row = Expression.Parameter(relation.Raw.ElementType, "basisDiagnostic");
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

        using var capture = new GraphRelationalInputProjectionCapture(platform.Context);
        var command = GraphRelationalSourceQuery
            .Select<object?[]>(relation.Raw, projection)
            .TagWith(GraphRelationalInputProjection.Tag)
            .CreateDbCommand();

        try
        {
            layout = capture.Require(cells.Count);

            return command;
        }
        catch
        {
            command.Dispose();

            throw;
        }
    }

    // WHY: System.Text.Json reads these properties for the diagnostic report.
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed record ReadFacts<T>(
        IReadOnlyList<T> Values,
        long Count,
        long? PeakRetained,
        long? RetainedAfterCleanup,
        bool NativeBasisQualified,
        bool NativeOrderIndexQualified,
        object? UnqualifiedShape = null
    );
}
