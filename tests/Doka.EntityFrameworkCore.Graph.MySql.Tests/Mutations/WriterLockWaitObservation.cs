namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Retains one actual requesting/blocking transaction edge without depending on lock-ID encoding.</summary>

// WHY: These positions mirror the probe's SQL projection; removing them changes the native query.
internal sealed record WriterLockWaitObservation(
    long WaitingThreadId,
    long BlockingThreadId,
    string WaitingTransactionId,
    string BlockingTransactionId,
    string WaitingState,

    // WHY: BlockingState mirrors a column of the probe's SQL projection; removing it changes the query.
    // ReSharper disable once NotAccessedPositionalProperty.Global
    string BlockingState,

    // WHY: WaitingQuery mirrors a column of the probe's SQL projection; removing it changes the query.
    // ReSharper disable once NotAccessedPositionalProperty.Global
    string? WaitingQuery,

    // WHY: BlockingQuery mirrors a column of the probe's SQL projection; removing it changes the query.
    // ReSharper disable once NotAccessedPositionalProperty.Global
    string? BlockingQuery,
    WriterNativeLockFacts Requested,
    WriterNativeLockFacts Blocking
);
