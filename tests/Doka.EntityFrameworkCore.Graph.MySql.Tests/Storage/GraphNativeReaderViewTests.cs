namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Reads every data reader member from the native MySQL reader, never from the Host's cleanup owner.</summary>
public sealed partial class GraphNativeReaderViewTests
{
    private const string Query = """
        SELECT
            CAST(7 AS SIGNED) AS `Number`,
            'abc' AS `Text`,
            x'0102' AS `Bytes`,
            CAST(2.50 AS DECIMAL(5,2)) AS `Amount`,
            CAST(1.5 AS DOUBLE) AS `Ratio`,
            CAST('2026-01-12 03:04:05' AS DATETIME) AS `Instant`,
            '0f8fad5b-d9cb-469f-a165-70867728950e' AS `Uid`,
            NULL AS `Missing`
        """;

    private readonly GraphDatabaseFixture _fixture;

    public GraphNativeReaderViewTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Values, metadata and navigation come from the native row; the forged owner is only disposed.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task DbDataReader_ForgedHostOwner_ReturnsTheNativeRowForEveryMember(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var run = await OpenAsync(target, cancellationToken);
        var view = run.View;
        var bytes = new byte[2];
        var chars = new char[3];
        var values = new object[8];
        var providerValues = new object[8];

        // Act
        // WHY: The test covers the view's synchronous reader members; their async overloads are covered separately.
        // ReSharper disable once MethodHasAsyncOverloadWithCancellation
        var read = view.Read();
        var boolean = view.GetBoolean(0);
        var small = view.GetByte(0);
        var shortNumber = view.GetInt16(0);
        var number = view.GetInt64(0);
        var character = view.GetChar(1);
        var text = view.GetString(1);
        var byteCount = view.GetBytes(2, 0, bytes, 0, bytes.Length);
        var charCount = view.GetChars(1, 0, chars, 0, chars.Length);
        var amount = view.GetDecimal(3);
        var ratio = view.GetDouble(4);
        var single = view.GetFloat(4);
        var instant = view.GetDateTime(5);
        var uid = view.GetGuid(6);
        var missing = view.IsDBNull(7);
        var missingAsync = await view.IsDBNullAsync(7, cancellationToken);
        var typedText = view.GetFieldValue<string>(1);
        var typedAmount = await view.GetFieldValueAsync<decimal>(3, cancellationToken);
        await using var stream = view.GetStream(2);
        var streamed = new byte[2];
        await stream.ReadExactlyAsync(streamed, cancellationToken);
        using var reader = view.GetTextReader(1);
        var textRead = await reader.ReadToEndAsync(cancellationToken);
        var count = view.GetValues(values);
        var providerCount = view.GetProviderSpecificValues(providerValues);
        var schema = view.GetSchemaTable();
        var shape = (view.FieldCount, view.VisibleFieldCount, view.Depth, view.HasRows, view.GetName(1),
            view.GetOrdinal("Amount"), view.GetDataTypeName(0), view.GetFieldType(1),
            view.GetProviderSpecificFieldType(3));

        var indexed = (view[0], view["Text"], view.GetValue(0), view.GetProviderSpecificValue(3));
        var remaining = 0;

        foreach (var _ in view)
        {
            remaining++;
        }

        // WHY: The synchronous NextResult is asserted next to its async overload on the same view.
        // ReSharper disable once MethodHasAsyncOverloadWithCancellation
        var next = view.NextResult();
        var nextAsync = await view.NextResultAsync(cancellationToken);

        // Assert
        Assert.True(read);
        Assert.True(boolean);
        Assert.Equal((byte)7, small);
        Assert.Equal((short)7, shortNumber);
        Assert.Equal(7L, number);
        Assert.Equal('a', character);
        Assert.Equal("abc", text);
        Assert.Equal(2L, byteCount);
        Assert.Equal(new byte[] { 1, 2 }, bytes);
        Assert.Equal(3L, charCount);
        Assert.Equal("abc", new string(chars));
        Assert.Equal(2.50m, amount);
        Assert.Equal(1.5d, ratio);
        Assert.Equal(1.5f, single);
        Assert.Equal(
            new DateTime(
                2026,
                1,
                12,
                3,
                4,
                5,
                DateTimeKind.Unspecified),
            instant);

        Assert.Equal(Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e"), uid);
        Assert.True(missing);
        Assert.True(missingAsync);
        Assert.Equal("abc", typedText);
        Assert.Equal(2.50m, typedAmount);
        Assert.Equal(new byte[] { 1, 2 }, streamed);
        Assert.Equal("abc", textRead);
        Assert.Equal(8, count);
        Assert.Equal(7L, Convert.ToInt64(values[0], CultureInfo.InvariantCulture));
        Assert.Equal(DBNull.Value, values[7]);
        Assert.Equal(8, providerCount);
        Assert.Equal(2.50m, providerValues[3]);
        Assert.Equal(
            "Text",
            schema!
                .Rows[1]["ColumnName"]);

        Assert.Equal(
            (8, 8, 0, true, "Text", 3, target.StartsWith("mariadb", StringComparison.Ordinal)
                ? "INT"
                : "BIGINT", typeof(string), typeof(decimal)),
            shape);

        Assert.Equal(7L, Convert.ToInt64(indexed.Item1, CultureInfo.InvariantCulture));
        Assert.Equal("abc", indexed.Item2);
        Assert.Equal(7L, Convert.ToInt64(indexed.Item3, CultureInfo.InvariantCulture));
        Assert.Equal(2.50m, indexed.Item4);
        Assert.Equal(0, remaining);
        Assert.False(next);
        Assert.False(nextAsync);
        Assert.Equal(0, run.Owner.Reads);
    }

    /// <summary>A member the native row cannot satisfy fails with the provider's own error.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task DbDataReader_InvalidNativeAccess_ThrowsTheProviderError(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var run = await OpenAsync(target, cancellationToken);
        var view = run.View;
        await view.ReadAsync(cancellationToken);

        // Act
        var cast = Record.Exception(() => view.GetInt32(1));
        var name = Record.Exception(() => view.GetOrdinal("Unknown"));
        var ordinal = Record.Exception(() => view[8]);
        var nullValue = Record.Exception(() => view.GetString(7));

        // Assert
        Assert.IsType<InvalidCastException>(cast, exactMatch: false);
        Assert.IsType<IndexOutOfRangeException>(name, exactMatch: false);
        Assert.IsType<ArgumentOutOfRangeException>(ordinal, exactMatch: false);
        Assert.IsType<InvalidCastException>(nullValue, exactMatch: false);
        Assert.Equal(0, run.Owner.Reads);
    }
}
