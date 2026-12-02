namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies an existing graph source without inventing a second source or predicate.</summary>
internal sealed record GraphHostReadSourceSelection(
    Type EntityType,
    GraphSourceKind Kind,
    string? EntityTypeName
);
