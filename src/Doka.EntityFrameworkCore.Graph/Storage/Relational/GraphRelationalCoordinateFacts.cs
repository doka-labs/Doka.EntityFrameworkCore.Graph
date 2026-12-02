namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains observed physical equality and its canonical coordinate transport codec.</summary>
internal sealed record GraphRelationalCoordinateFacts(
    GraphNativeValueFacts Value,
    string EqualityFamily,
    string? CollationIdentity
);
