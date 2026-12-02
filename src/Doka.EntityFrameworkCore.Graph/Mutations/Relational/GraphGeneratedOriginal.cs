namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Transfers one bounded, explicitly attributed complete native generated original.</summary>
internal sealed record GraphGeneratedOriginal(
    long Ordinal,
    GraphRelationalMutationRow Row
);
