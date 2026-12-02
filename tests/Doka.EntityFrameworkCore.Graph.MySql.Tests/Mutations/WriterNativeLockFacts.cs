namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Retains native lock mode/type/location, including legitimate nullable index or key text.</summary>
internal sealed record WriterNativeLockFacts(
    string Mode,
    string Type,
    string Table,
    string? Index,
    string? Data
);
