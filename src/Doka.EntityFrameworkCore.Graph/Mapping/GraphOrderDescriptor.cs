namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Preserves an ordered finalized native property.</summary>
internal sealed record GraphOrderDescriptor(
    GraphPropertyDescriptor Property,
    bool Descending
);
