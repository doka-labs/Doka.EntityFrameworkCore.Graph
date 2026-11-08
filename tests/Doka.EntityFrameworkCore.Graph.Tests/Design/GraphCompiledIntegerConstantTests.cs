using System.Text.Json.Nodes;

namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Preserves primitive integer identity through the compiled manifest boundary.</summary>
public sealed class GraphCompiledIntegerConstantTests
{
    /// <summary>Reconstructs each signed and unsigned integer without numeric promotion.</summary>
    /// <typeparam name="TKey">The exact primitive integer type recorded in the manifest.</typeparam>
    /// <param name="expected">A boundary or zero value of the declared primitive type.</param>
    [Theory]
    [InlineData(long.MinValue)]
    [InlineData(0L)]
    [InlineData(long.MaxValue)]
    [InlineData(int.MinValue)]
    [InlineData(0)]
    [InlineData(int.MaxValue)]
    [InlineData(short.MinValue)]
    [InlineData((short)0)]
    [InlineData(short.MaxValue)]
    [InlineData(byte.MinValue)]
    [InlineData(byte.MaxValue)]
    [InlineData(ulong.MinValue)]
    [InlineData(ulong.MaxValue)]
    [InlineData(uint.MinValue)]
    [InlineData(uint.MaxValue)]
    [InlineData(ushort.MinValue)]
    [InlineData(ushort.MaxValue)]
    [InlineData(sbyte.MinValue)]
    [InlineData((sbyte)0)]
    [InlineData(sbyte.MaxValue)]
    public void FixedIntegerKeepsItsExactPrimitiveType<TKey>(
        TKey expected
    )
        where TKey : struct
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, expected));

        // Act
        var restored = GraphCompiledModelBindings.Read(context.Model, typeof(IntegerGraph<TKey>));

        // Assert
        Assert.Equal(expected, Assert.IsType<TKey>(restored.FixedInstanceKey));
        Assert.Equal(typeof(TKey), restored.GraphKeyType);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Rejects malformed, out-of-range, and noninteger declarations at the same boundary.</summary>
    /// <param name="type">The corrupted constant's declared CLR type.</param>
    /// <param name="value">The encoded integer text.</param>
    [Theory]
    [InlineData(typeof(long), "9223372036854775808")]
    [InlineData(typeof(int), "2147483648")]
    [InlineData(typeof(short), "32768")]
    [InlineData(typeof(byte), "256")]
    [InlineData(typeof(ulong), "18446744073709551616")]
    [InlineData(typeof(uint), "4294967296")]
    [InlineData(typeof(ushort), "65536")]
    [InlineData(typeof(sbyte), "128")]
    [InlineData(typeof(long), "not-an-integer")]
    [InlineData(typeof(decimal), "1")]
    public void InvalidIntegerCannotPublishAFixedInstance(
        Type type,
        string value
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, 1L));
        var runtime = (RuntimeModel)context.Model;
        var manifest = JsonNode.Parse((string)runtime.FindAnnotation(GraphManifest.AnnotationName)!.Value!)!;
        var constant = manifest[1]![0]![8]!;
        constant[0] = GraphCompiledModelBindings.TypeToken(type);
        constant[1] = "integer";
        constant[2] = value;
        runtime.SetAnnotation(GraphManifest.AnnotationName, manifest.ToJsonString());

        // Act
        var failure = Record.Exception(() => GraphCompiledModelBindings.Read(runtime, typeof(IntegerGraph<long>)));

        // Assert
        Assert.Equal(
            GraphMappingFailureReason.InvalidManifest,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static void Configure<TKey>(
        ModelBuilder model,
        TKey value
    )
        where TKey : struct
    {
        model
            .Entity<FixedNode>()
            .ToTable("PrimitiveIntegerNodes")
            .HasKey(row => row.Id);

        model
            .Entity<FixedNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model.HasGraph<IntegerGraph<TKey>>(graph =>
        {
            graph
                .IsDirected()
                .FixedInstance(value);

            graph.Nodes<FixedNode>(node => node.HasNodeKey(row => row.Id));
        });
    }

    private sealed class IntegerGraph<TKey> : GraphAccess<TKey, long>
        where TKey : notnull { }
}
