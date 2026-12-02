namespace Doka.EntityFrameworkCore.Graph.Postgres;

/// <summary>Retains actual preset PostgreSQL index limits for precisely one owned native session.</summary>
internal sealed record PostgresGraphLookupLimits(
    int BlockSize,
    int MaximumKeys,
    int MaximumCharacterBytes
);
