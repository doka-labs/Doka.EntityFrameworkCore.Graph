namespace Doka.EntityFrameworkCore.Graph.Tests;

// WHY: These projections are expression trees, which cannot contain tuple literals (CS8143).
// ReSharper disable SimplifyTupleCreation
/// <summary>Checks wide tuple input preparation through the actual native query compilation pipeline.</summary>
public sealed class GraphRelationalInputProjectionTests
{
    /// <summary>Preserves explicitly constructed scalar cells and native parameters across three Rest tails.</summary>
    [Fact]
    public void Prepare_ExplicitWideTuple_PreservesLogicalAndParameterOrder()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        long[] values = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22];
        var query = context
            .Set<BasicNode>()
            .Select(row
                => new
                    ValueTuple<long, long, long, long, long, long, long, ValueTuple<long, long, long, long, long, long,
                        long, ValueTuple<long, long, long, long, long, long, long, ValueTuple<long>>>>(
                        row.Rank + values[0],
                        row.Rank + values[1],
                        row.Rank + values[2],
                        row.Rank + values[3],
                        row.Rank + values[4],
                        row.Rank + values[5],
                        row.Rank + values[6],
                        new ValueTuple<long, long, long, long, long, long, long,
                            ValueTuple<long, long, long, long, long, long, long, ValueTuple<long>>>(
                            row.Rank + values[7],
                            row.Rank + values[8],
                            row.Rank + values[9],
                            row.Rank + values[10],
                            row.Rank + values[11],
                            row.Rank + values[12],
                            row.Rank + values[13],
                            new ValueTuple<long, long, long, long, long, long, long, ValueTuple<long>>(
                                row.Rank + values[14],
                                row.Rank + values[15],
                                row.Rank + values[16],
                                row.Rank + values[17],
                                row.Rank + values[18],
                                row.Rank + values[19],
                                row.Rank + values[20],
                                new ValueTuple<long>(row.Rank + values[21])))));

        // Act
        using var command = Prepare(context, query, out var layout);
        var parameters = ParameterValues(command);

        // Assert
        Assert.True(layout.IsIdentity);
        Assert.Equal(values, parameters);
        Assert.Equal(22, layout.Ordinals.Length);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Retains the logical order of a folded constant tail after repeated mapped head cells.</summary>
    [Fact]
    public void Prepare_ConstantWideTail_PreservesPhysicalOrdinalsAndLiteralValues()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var query = context
            .Set<BasicNode>()
            .Select(row
                => new
                    ValueTuple<long, long, long, long, long, long, long, ValueTuple<long, long, long, long, long, long,
                        long, ValueTuple<long, long, long, long, long, long, long, ValueTuple<long>>>>(
                        row.Rank,
                        row.Rank,
                        row.Rank,
                        row.Rank,
                        row.Rank,
                        row.Rank,
                        row.Rank,
                        new ValueTuple<long, long, long, long, long, long, long,
                            ValueTuple<long, long, long, long, long, long, long, ValueTuple<long>>>(
                            8L,
                            9L,
                            10L,
                            11L,
                            12L,
                            13L,
                            14L,
                            new ValueTuple<long, long, long, long, long, long, long, ValueTuple<long>>(
                                15L,
                                16L,
                                17L,
                                18L,
                                19L,
                                20L,
                                21L,
                                new ValueTuple<long>(22L)))));

        // Act
        using var command = Prepare(context, query, out var layout);

        // Assert
        Assert.Equal([0, 0, 0, 0, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15], layout.Ordinals);

        Assert.Empty(command.Parameters);

        // WHY: Resolve each logical tail cell through its published ordinal; SQL text is the public prepared result.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 7; index < layout.Ordinals.Length; index++)
        {
            var alias = layout.PhysicalAliases[layout.Ordinals[index]];
            var literal = (index + 1).ToString(CultureInfo.InvariantCulture);
            Assert.Contains(literal + " AS `" + alias + "`", command.CommandText, StringComparison.Ordinal);
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Publishes cached layout with fresh deepest-tail parameter values on each command preparation.</summary>
    [Fact]
    public void Prepare_CapturedWideTuple_ReusesLayoutAndRefreshesDeepestRuntimeValue()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var supplied = (1L, 2L, 3L, 4L, 5L, 6L, 7L, 8L, 9L, 10L, 11L, 12L, 13L, 14L, 15L, 16L, 17L, 18L, 19L, 20L, 21L,
            22L);

        var query = context
            .Set<BasicNode>()
            .Select(_ => supplied);

        // Act
        using var first = Prepare(context, query, out var firstLayout);
        var firstValues = ParameterValues(first);
        supplied.Item22 = 9022L;
        using var second = Prepare(context, query, out var secondLayout);
        var secondValues = ParameterValues(second);

        // Assert
        Assert.Same(firstLayout, secondLayout);
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22], firstValues);

        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 9022], secondValues);

        Assert.Equal(
            22,
            firstLayout
                .Ordinals
                .Distinct()
                .Count());

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static DbCommand Prepare<T>(
        MappingContext context,
        IQueryable<T> query,
        out GraphRelationalInputProjectionLayout layout
    )
    {
        using var capture = new GraphRelationalInputProjectionCapture(context);
        var command = query
            .TagWith(GraphRelationalInputProjection.Tag)
            .CreateDbCommand();

        try
        {
            layout = capture.Require(22);

            return command;
        }
        catch
        {
            command.Dispose();

            throw;
        }
    }

    private static long[] ParameterValues(
        DbCommand command
    )
    {
        var values = new long[command.Parameters.Count];

        // WHY: Preserve command parameter ordinal order while filling the exact-sized result buffer.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < values.Length; index++)
        {
            values[index] = Assert.IsType<long>(command.Parameters[index].Value);
        }

        return values;
    }
}
