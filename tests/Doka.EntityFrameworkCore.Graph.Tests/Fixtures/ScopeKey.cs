namespace Doka.EntityFrameworkCore.Graph.Tests;

public readonly record struct ScopeKey(
    Guid TenantId,
    Guid SourceId
);
