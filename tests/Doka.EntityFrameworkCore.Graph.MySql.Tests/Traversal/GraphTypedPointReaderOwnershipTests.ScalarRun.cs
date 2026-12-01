namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTypedPointReaderOwnershipTests
{
    private sealed record ScalarRun(
        Exception? Failure,
        object?[]? Values,
        OwnedReader? Owner,
        bool NativeClosed,
        IReadOnlyCollection<Exception> CleanupFailures,
        long? RetainedRecords,
        int Live
    );
}
