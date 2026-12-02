namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Keeps native endpoint existence, canonical identity, admission and ambiguity together.</summary>
internal sealed record GraphRelationalSetEndpoint(
    Expression Key,
    Expression Exists,
    Expression Admitted,
    Expression Claims
);
