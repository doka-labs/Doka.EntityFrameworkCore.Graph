namespace Doka.Graph.Testing;

/// <summary>Retains the exact fixture parameter domain used for native plan compilation.</summary>
internal sealed record GraphExplainParameter(
    string Name,
    string DbType,
    string? NativeType,
    int Size,
    byte Precision,
    byte Scale,
    object? Value
);
