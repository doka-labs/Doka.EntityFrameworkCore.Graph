namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Names a real mapped column without retaining source row values or SQL fragments.</summary>
internal sealed record GraphRelationalColumnAddress(
    string? Schema,
    string Table,
    string Column
);
