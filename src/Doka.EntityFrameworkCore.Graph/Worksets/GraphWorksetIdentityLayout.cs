namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Separates native physical operation keys from complete graph and node equality values.</summary>
/// <param name="ScopeKeyed">Whether complete graph scope fits the native owner and sequence key.</param>
/// <param name="IdentityKeyed">Whether the complete node identity additionally fits the native key.</param>
internal readonly record struct GraphWorksetIdentityLayout(
    bool ScopeKeyed,
    bool IdentityKeyed
);
