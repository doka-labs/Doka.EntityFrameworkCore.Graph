namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Holds a convention property and its native order direction.</summary>
internal sealed record GraphBoundOrder(
    IConventionProperty Property,
    bool Descending
);
