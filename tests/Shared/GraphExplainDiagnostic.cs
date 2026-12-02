namespace Doka.Graph.Testing;

/// <summary>Records a native source plan or its explicit diagnostic failure.</summary>
internal sealed record GraphExplainDiagnostic(
    string Shape,
    string Sql,
    IReadOnlyList<GraphExplainParameter> Parameters,
    string? Json,
    int? NativeError,
    string? DiagnosticError
);
