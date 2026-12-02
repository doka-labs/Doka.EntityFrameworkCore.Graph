namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Distinguishes protected before-images from cleanup after Host cascades or retirement.</summary>
internal enum GraphAdjacencyWithdrawalIntent
{
    /// <summary>The authoritative original still exists and its complete contribution is mandatory.</summary>
    ProtectedBeforeHost,

    /// <summary>Preparation proved coverage before Host foreign keys could cascade derived rows.</summary>
    PreparedAfterHost,

    /// <summary>Inactive cleanup storage may only lose contributions.</summary>
    Retiring,
}
