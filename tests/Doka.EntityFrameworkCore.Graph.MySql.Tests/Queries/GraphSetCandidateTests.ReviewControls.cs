namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphSetCandidateTests
{
    public static IEnumerable<TheoryDataRow<string, string>> VolatileCases()
    {
        var selectedTargets = MariaDbTarget.Selected();

        // WHY: Preserve catalog order when generating each selected native target's test cases.
        // ReSharper disable once LoopCanBeConvertedToQuery
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
        {
            var target = selectedTargets[targetIndex];
            foreach (var shape in new[]
                {
                    "projection",
                    "private-projection",
                    "filter",
                    "order",
                    "Host-filter",
                })
            {
                yield return new TheoryDataRow<string, string>(target.Alias, shape);
            }
        }
    }

    public static IEnumerable<TheoryDataRow<string, bool>> GeneratedColumnCases()
    {
        var selectedTargets = MariaDbTarget.Selected();

        // WHY: Preserve catalog order when generating each selected native target's test cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
        {
            var target = selectedTargets[targetIndex];
            yield return new TheoryDataRow<string, bool>(target.Alias, false);
            yield return new TheoryDataRow<string, bool>(target.Alias, true);
        }
    }

    private async Task<bool> BasisHasIndexAsync<T>(
        GraphQuery<T> query,
        CancellationToken cancellationToken
    )
    {
        await using var read = new GraphQueryReadContext(query.Plan.Options, cancellationToken, SetQueryOperation.Page);
        var relation = await query.OpenAsync(read, cancellationToken);
        var basis = await GraphQueryPageBasis<T>.TryOpenAsync(relation, read, cancellationToken);

        if (basis?.HasOrderIndex is not true)
        {
            await using var command = GraphSetCandidateComparisonTests.CreateBasisCommand(
                relation,
                read,
                out var layout);

            var original = command.CommandText;
            command.CommandText = $$"""
                SELECT diagnostic.*
                FROM (
                {{original}}
                ) AS diagnostic
                WHERE 1 = 0
                """;

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var schema = reader.GetColumnSchema();
            var fields = GraphResultBasisOrderIndex.Qualify(
                layout,
                relation.RawOrder,
                schema,
                read.PageBasisPlatform!.CanIndex,
                ordinal => "p" + ordinal);

            _output.WriteLine(
                "NULLABLE_BASIS_INDEX_DIAGNOSTIC "
                + JsonSerializer.Serialize(
                    new
                    {
                        BasisExists = basis is not null,
                        layout.TotalNativeProjection,
                        layout.StableNativeValues,
                        layout.RepeatableNativeEvaluation,
                        IndexFields = fields,
                        Sql = original,
                        Shape = GraphResultBasisQualification.Inspect(layout, relation.RawOrder, false, true),
                        Orders = relation.RawOrder.Select((term, index) => new
                        {
                            ModelType = term.Key.ReturnType.FullName,
                            MappingType = layout.Mappings[layout.Ordinals[index + 1]].ClrType.FullName,
                            layout.Mappings[layout.Ordinals[index + 1]].StoreType,
                            NativeType = schema[layout.Ordinals[index + 1]].DataType?.FullName,
                            NativeName = schema[layout.Ordinals[index + 1]].DataTypeName,
                            Converter = term.PositionConverter?.GetType()
                                .FullName,
                        }),
                    }));
        }

        return basis?.HasOrderIndex ?? false;
    }

    private static async Task<bool> BasisQualifiesAsync<T>(
        GraphQuery<T> query,
        CancellationToken cancellationToken
    )
    {
        await using var read = new GraphQueryReadContext(query.Plan.Options, cancellationToken, SetQueryOperation.Page);
        var relation = await query.OpenAsync(read, cancellationToken);
        var basis = await GraphQueryPageBasis<T>.TryOpenAsync(relation, read, cancellationToken);

        return basis is not null;
    }

    /// <summary>Has a native decimal domain wider than the Host materialization type.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class WideOutputHost
    {
        /// <summary>Gets or sets the physical Host identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the selected CLR decimal value.</summary>
        public decimal Amount { get; set; }
    }

    /// <summary>Exercises actual native VIRTUAL and STORED output carriers.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class GeneratedOutputHost
    {
        /// <summary>Gets or sets the physical Host identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the server-generated output value.</summary>
        public long Generated { get; set; }
    }

    /// <summary>Owns an output-only native filter independently of the graph's stable node source.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class VolatileOutputHost
    {
        /// <summary>Gets or sets the physical Host identity.</summary>
        public long Id { get; set; }
    }
}
