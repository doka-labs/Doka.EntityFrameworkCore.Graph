namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

internal sealed record NativeCommandObservation(
    string Kind,
    string Sql,
    IReadOnlyList<NativeParameterObservation> Parameters,
    bool HasTransaction,
    int OpenReadersAtStart
);
