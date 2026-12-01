namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphInvalidModelTests
{
    /// <summary>Captures each supported component shape without invoking its composition constructor.</summary>
    [Theory]
    [InlineData("scalar")]
    [InlineData("anonymous")]
    [InlineData("record")]
    [InlineData("tuple")]
    [InlineData("throwing")]
    public void Create_ComponentShapes_SupportScalarAnonymousRecordAndTupleWithoutRunningConstructors(
        string shape
    )
    {
        // Arrange
        Func<object> create = shape switch
        {
            "scalar" => () => GraphKey.Components((PersonId key) => key.Value, value => new PersonId(value)),
            "anonymous" => () => GraphKey.Components(
                (ResourceKey key) => new
                {
                    key.Kind,
                    key.LocalId,
                },
                parts => new ResourceKey(parts.Kind, parts.LocalId)),
            "record" => () => GraphKey.Components(
                (ResourceKey key) => new ResourceParts(key.Kind, key.LocalId),
                parts => new ResourceKey(parts.Kind, parts.LocalId)),
            "tuple" => () => GraphKey.Components(

                // WHY: Key components are expression trees, which cannot contain tuple literals (CS8143).
                // ReSharper disable once SimplifyTupleCreation
                (ResourceKey key) => new ValueTuple<byte, long>(key.Kind, key.LocalId),
                parts => new ResourceKey(parts.Item1, parts.Item2)),
            "throwing" => () => GraphKey.Components(
                (ResourceKey key) => new ThrowingParts(key.Kind, key.LocalId),
                parts => new ResourceKey(parts.Kind, parts.LocalId)),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };

        // Act
        var result = create();

        // Assert
        Assert.NotNull(result);
    }
}
