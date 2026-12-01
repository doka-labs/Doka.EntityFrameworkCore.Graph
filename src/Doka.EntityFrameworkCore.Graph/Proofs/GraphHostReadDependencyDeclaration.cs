namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains one complete domain projection over an exact mapped host root.</summary>
internal sealed record GraphHostReadDependencyDeclaration(
    Type EntityType,
    string? EntityTypeName,
    GraphSelection? DomainKey
);
