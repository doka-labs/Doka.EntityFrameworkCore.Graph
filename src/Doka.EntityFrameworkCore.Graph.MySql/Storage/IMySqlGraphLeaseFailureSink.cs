namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Retains independent acquisition cleanup for an outer mutation boundary with its own primary.</summary>
internal interface IMySqlGraphLeaseFailureSink
{
    /// <summary>Captures one actual lease-open cleanup failure without replacing the original exception.</summary>
    void RecordLeaseCleanup(
        Exception cleanup
    );
}
