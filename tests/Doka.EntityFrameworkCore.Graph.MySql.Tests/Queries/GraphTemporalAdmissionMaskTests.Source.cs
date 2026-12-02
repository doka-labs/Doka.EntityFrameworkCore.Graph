namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTemporalAdmissionMaskTests
{
    /// <summary>Decodes every valid combination without merging source and target admission.</summary>
    /// <param name="mask">The native two-bit scalar.</param>
    /// <param name="source">The expected source flag.</param>
    /// <param name="target">The expected target flag.</param>
    [Theory]
    [InlineData(0, false, false)]
    [InlineData(1, true, false)]
    [InlineData(2, false, true)]
    [InlineData(3, true, true)]
    public void Source_MaskDecoding_KeepsTheTwoIndependentFlags(
        int mask,
        bool source,
        bool target
    )
    {
        // Arrange: The theory supplies the native scalar and its independent expected flags.

        // Act
        var sourceAllowed = GraphEndpointAdmissionMask.Source(mask);
        var targetAllowed = GraphEndpointAdmissionMask.Target(mask);

        // Assert
        Assert.Equal(source, sourceAllowed);
        Assert.Equal(target, targetAllowed);
    }

    /// <summary>Rejects invalid native transport before exposing either endpoint flag.</summary>
    /// <param name="mask">The out-of-domain native scalar.</param>
    [Theory]
    [InlineData(-1)]
    [InlineData(4)]
    public void Source_InvalidNativeMask_IsRejectedBeforeEitherFlagIsUsed(
        int mask
    )
    {
        // Arrange: The theory supplies an out-of-domain native scalar.

        // Act
        var failure = Assert.Throws<GraphQueryException>(() => GraphEndpointAdmissionMask.Source(mask));

        // Assert
        Assert.Equal(GraphQueryFailureReason.QualificationUndetermined, failure.Reason);
    }
}
