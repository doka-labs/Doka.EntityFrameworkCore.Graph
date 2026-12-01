namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Declares a complete private proof table without claiming initialized or coordinated data.</summary>
internal sealed record GraphPrivateProofDescriptor(
    string TableName,
    string? Schema,
    bool Version,
    bool Incarnation
);
