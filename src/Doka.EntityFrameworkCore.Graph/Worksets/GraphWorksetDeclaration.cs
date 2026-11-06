namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains only the explicitly selected physical installed-workspace addresses.</summary>
internal sealed record GraphWorksetDeclaration(
    string TablePrefix,
    string? Schema
);
