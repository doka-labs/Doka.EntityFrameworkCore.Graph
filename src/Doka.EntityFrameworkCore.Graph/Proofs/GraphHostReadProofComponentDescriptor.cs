namespace Doka.EntityFrameworkCore.Graph;

/// <summary>References exactly one existing host role or private component and its qualified source address.</summary>
internal sealed record GraphHostReadProofComponentDescriptor(
    GraphRoleDescriptor? HostRole,
    GraphPrivateProofDescriptor? PrivateProofs,
    string? SourcePath
);
