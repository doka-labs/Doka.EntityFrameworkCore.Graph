namespace Doka.EntityFrameworkCore.Graph;

internal sealed record GraphVersionIdentity(
    string Source,
    IReadOnlyList<GraphVersionField> Values
);
