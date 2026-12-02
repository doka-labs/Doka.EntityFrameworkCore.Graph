namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed record OptionalRelationValues(
    GraphValue<string> Origin,
    GraphValue<string?> Note
);
