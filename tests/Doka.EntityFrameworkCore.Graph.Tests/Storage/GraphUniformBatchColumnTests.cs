namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks parameter sharing eligibility without evaluating native binding or user callbacks.</summary>
public sealed class GraphUniformBatchColumnTests
{
    /// <summary>Uses exact built-in values rather than reference identity or native SQL comparison.</summary>
    /// <param name="kind">The immutable supported runtime value kind.</param>
    [Theory]
    [InlineData("bool")]
    [InlineData("byte")]
    [InlineData("sbyte")]
    [InlineData("short")]
    [InlineData("ushort")]
    [InlineData("int")]
    [InlineData("uint")]
    [InlineData("long")]
    [InlineData("ulong")]
    [InlineData("char")]
    [InlineData("string")]
    [InlineData("guid")]
    [InlineData("enum")]
    public void TryGet_EqualImmutableColumnValues_CanShareOneParameter(
        string kind
    )
    {
        // Arrange
        var mapping = new IntTypeMapping("integer");
        object?[][] rows = [[Value(kind)], [Value(kind)], [Value(kind)]];

        // Act
        var reusable = GraphUniformBatchColumn.TryGet(mapping, rows, 0, out var value);

        // Assert
        Assert.True(reusable);
        Assert.Equal(rows[0][0], value);
        Assert.Equal(
            rows[0][0]
                ?.GetType(),
            value?.GetType());
    }

    /// <summary>Case-insensitive native collations cannot merge distinct bound string values.</summary>
    [Fact]
    public void TryGet_Strings_RequireOrdinalEquality()
    {
        // Arrange
        var mapping = new StringTypeMapping("text", DbType.String);
        object?[][] rows = [["Case"], ["case"]];

        // Act
        var reusable = GraphUniformBatchColumn.TryGet(mapping, rows, 0, out var value);

        // Assert
        Assert.False(reusable);
        Assert.Null(value);
    }

    /// <summary>Different immutable string objects retain the same exact bound value.</summary>
    [Fact]
    public void TryGet_EqualStringContents_DoNotRequireReferenceIdentity()
    {
        // Arrange
        var mapping = new StringTypeMapping("text", DbType.String);
        object?[][] rows = [[new string("same".AsSpan())], [new string("same".AsSpan())]];

        // Act
        var reusable = GraphUniformBatchColumn.TryGet(mapping, rows, 0, out var value);

        // Assert
        Assert.NotSame(rows[0][0], rows[1][0]);
        Assert.True(reusable);
        Assert.Same(rows[0][0], value);
    }

    /// <summary>Matching numeric magnitude cannot collapse different runtime input types or enum kinds.</summary>
    /// <param name="kind">The input-type mismatch.</param>
    [Theory]
    [InlineData("numeric")]
    [InlineData("enum")]
    [InlineData("enum-numeric")]
    public void TryGet_MatchingMagnitude_RequiresTheSameActualRuntimeType(
        string kind
    )
    {
        // Arrange
        var mapping = new IntTypeMapping("integer");
        object?[][] rows = kind switch
        {
            "numeric" => [[1], [1L]],
            "enum" => [[SampleEnum.One], [OtherEnum.One]],
            _ => [[SampleEnum.One], [1]],
        };

        // Act
        var reusable = GraphUniformBatchColumn.TryGet(mapping, rows, 0, out var value);

        // Assert
        Assert.False(reusable);
        Assert.Null(value);
    }

    /// <summary>All-null inputs share only when no arbitrary converter participates.</summary>
    [Fact]
    public void TryGet_UnconvertedAllNullColumn_CanShareNull()
    {
        // Arrange
        var mapping = new IntTypeMapping("integer");
        object?[][] rows = [[null], [null]];

        // Act
        var reusable = GraphUniformBatchColumn.TryGet(mapping, rows, 0, out var value);

        // Assert
        Assert.True(reusable);
        Assert.Null(value);
    }

    /// <summary>A null mixed with a present input preserves the original per-cell path.</summary>
    /// <param name="nullFirst">Whether the absent input appears first.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TryGet_NullAndPresentValues_CannotShare(
        bool nullFirst
    )
    {
        // Arrange
        var mapping = new IntTypeMapping("integer");
        object?[][] rows = nullFirst
            ? [[null], [1]]
            : [[1], [null]];

        // Act
        var reusable = GraphUniformBatchColumn.TryGet(mapping, rows, 0, out var value);

        // Assert
        Assert.False(reusable);
        Assert.Null(value);
    }

    /// <summary>Excluded values remain per-cell even if every array slot references the same object.</summary>
    /// <param name="kind">The unsupported runtime kind.</param>
    [Theory]
    [InlineData("double")]
    [InlineData("float")]
    [InlineData("decimal")]
    [InlineData("datetime")]
    [InlineData("datetimeoffset")]
    [InlineData("bytes")]
    [InlineData("objects")]
    public void TryGet_UnsupportedRuntimeValues_NeverShare(
        string kind
    )
    {
        // Arrange
        var mapping = new IntTypeMapping("integer");
        var unsupported = kind switch
        {
            "double" => 1d,
            "float" => 1f,
            "decimal" => 1m,
            "datetime" => new DateTime(
                2026,
                1,
                1,
                0,
                0,
                0,
                DateTimeKind.Utc),
            "datetimeoffset" => DateTimeOffset.UnixEpoch,
            "bytes" => new byte[] { 1, 2 },
            _ => new object(),
        };

        object?[][] rows = [[unsupported], [unsupported]];

        // Act
        var reusable = GraphUniformBatchColumn.TryGet(mapping, rows, 0, out var value);

        // Assert
        Assert.False(reusable);
        Assert.Null(value);
    }

    /// <summary>Custom equality is never called while deciding whether a column can be shared.</summary>
    [Fact]
    public void TryGet_CustomEquality_IsNotEvaluated()
    {
        // Arrange
        var mapping = new IntTypeMapping("integer");
        var custom = new EqualityTrap();
        object?[][] rows = [[custom], [custom]];

        // Act
        var reusable = GraphUniformBatchColumn.TryGet(mapping, rows, 0, out var value);

        // Assert
        Assert.False(reusable);
        Assert.Null(value);
        Assert.Equal(0, custom.Calls);
    }

    /// <summary>Arbitrary converters remain per-cell, including all-null columns and internal defaults.</summary>
    /// <param name="allNull">Whether every input is null.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TryGet_CustomConverter_IsNeverExecutedOrShared(
        bool allNull
    )
    {
        // Arrange
        var tracker = new ConverterCalls();
        var converter = new ValueConverter<int, int>(
            modelValue => tracker.Observe(modelValue),
            providerValue => providerValue);

        var mapping = (RelationalTypeMapping)new IntTypeMapping("integer").WithComposedConverter(converter);
        object? cell = allNull
            ? null
            : 1;

        object?[][] rows = [[cell], [cell]];

        // Act
        var reusable = GraphUniformBatchColumn.TryGet(mapping, rows, 0, out var value);
        var defaultReusable = GraphUniformBatchColumn.CanReuseValue(mapping, cell);

        // Assert
        Assert.False(reusable);
        Assert.False(defaultReusable);
        Assert.Null(value);
        Assert.Equal(0, tracker.Calls);
    }

    /// <summary>Only the exact framework enum codec supplies the known pure conversion contract.</summary>
    [Fact]
    public void TryGet_ExactFrameworkEnumConverter_CanShareEnumValues()
    {
        // Arrange
        var mapping = (RelationalTypeMapping)new IntTypeMapping("integer")
            .WithComposedConverter(new EnumToNumberConverter<SampleEnum, int>());

        object?[][] rows = [[SampleEnum.One], [SampleEnum.One]];

        // Act
        var reusable = GraphUniformBatchColumn.TryGet(mapping, rows, 0, out var value);

        // Assert
        Assert.True(reusable);
        Assert.Equal(SampleEnum.One, Assert.IsType<SampleEnum>(value));
    }

    /// <summary>Subclasses and composed converters cannot inherit a pure-codec permission.</summary>
    /// <param name="composed">Whether the codec is composed rather than subclassed.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TryGet_ModifiedFrameworkEnumConverters_RemainPerCell(
        bool composed
    )
    {
        // Arrange
        var converter = composed
            ? new EnumToNumberConverter<SampleEnum, int>().ComposeWith(
                new ValueConverter<int, int>(
                    modelValue => modelValue,
                    providerValue => providerValue))
            : new DerivedEnumConverter();

        var mapping = (RelationalTypeMapping)new IntTypeMapping("integer").WithComposedConverter(converter);
        object?[][] rows = [[SampleEnum.One], [SampleEnum.One]];

        // Act
        var reusable = GraphUniformBatchColumn.TryGet(mapping, rows, 0, out var value);

        // Assert
        Assert.False(reusable);
        Assert.Null(value);
    }

    /// <summary>Uniformity in one selected column cannot hide distinct values in its neighbor.</summary>
    [Fact]
    public void TryGet_Columns_ArePlannedIndependently()
    {
        // Arrange
        var mapping = new IntTypeMapping("integer");
        object?[][] rows = [[1, 2], [1, 3]];

        // Act
        var first = GraphUniformBatchColumn.TryGet(mapping, rows, 0, out var firstValue);
        var second = GraphUniformBatchColumn.TryGet(mapping, rows, 1, out var secondValue);

        // Assert
        Assert.True(first);
        Assert.Equal(1, firstValue);
        Assert.False(second);
        Assert.Null(secondValue);
    }

    /// <summary>Each command chunk uses its own value even when the complete input is nonuniform.</summary>
    [Fact]
    public void TryGet_Chunks_DoNotReuseAnEarlierChunksValue()
    {
        // Arrange
        var mapping = new IntTypeMapping("integer");
        object?[][] rows = [[11], [11], [22], [22]];

        // Act
        var first = GraphUniformBatchColumn.TryGet(mapping, rows, 0, 2, 0, out var firstValue);
        var second = GraphUniformBatchColumn.TryGet(mapping, rows, 2, 2, 0, out var secondValue);
        var whole = GraphUniformBatchColumn.TryGet(mapping, rows, 0, out var wholeValue);

        // Assert
        Assert.True(first);
        Assert.True(second);
        Assert.Equal(11, firstValue);
        Assert.Equal(22, secondValue);
        Assert.False(whole);
        Assert.Null(wholeValue);
    }

    /// <summary>An empty chunk cannot invent an input value.</summary>
    [Fact]
    public void TryGet_EmptyInput_HasNoSharedValue()
    {
        // Arrange
        var mapping = new IntTypeMapping("integer");

        // Act
        var reusable = GraphUniformBatchColumn.TryGet(mapping, [], 0, out var value);

        // Assert
        Assert.False(reusable);
        Assert.Null(value);
    }

    private static object Value(
        string kind
    ) => kind switch
    {
        "bool" => true,
        "byte" => (byte)1,
        "sbyte" => (sbyte)1,
        "short" => (short)1,
        "ushort" => (ushort)1,
        "int" => 1,
        "uint" => 1U,
        "long" => 1L,
        "ulong" => 1UL,
        "char" => 'a',
        "string" => "same",
        "guid" => Guid.Parse("1B453428-CAAA-4007-8771-726A6602E1DA"),
        _ => SampleEnum.One,
    };

    private enum SampleEnum { One = 1 }

    private enum OtherEnum { One = 1 }

    private sealed class DerivedEnumConverter : EnumToNumberConverter<SampleEnum, int>;

    private sealed class ConverterCalls
    {
        internal int Calls { get; private set; }

        internal int Observe(
            int value
        )
        {
            Calls++;

            return value;
        }
    }

    private sealed class EqualityTrap
    {
        internal int Calls { get; private set; }

        public override bool Equals(
            object? obj
        )
        {
            Calls++;

            throw new InvalidOperationException("Custom input equality must not be evaluated.");
        }

        public override int GetHashCode() => 0;
    }
}
