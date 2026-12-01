namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

internal sealed record NativeParameterObservation(
    string Name,
    DbType DbType,
    string NativeType,
    int Size,
    byte Precision,
    byte Scale,
    object? Value
);
