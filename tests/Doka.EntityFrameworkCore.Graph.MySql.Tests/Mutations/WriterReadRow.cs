namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Retains narrow stored values without materializing a tracked host entity.</summary>

// WHY: These positions mirror the native and EF projections that fill the row; removing them changes both queries.
internal sealed record WriterReadRow(
    long StorageId,

    // WHY: GraphId mirrors a column of the native and EF projections; removing it changes both queries.
    // ReSharper disable once NotAccessedPositionalProperty.Global
    long GraphId,
    Guid PublicId,
    long TenantId,
    bool Enabled,
    bool Deleted,
    long Version,
    string Payload
);
