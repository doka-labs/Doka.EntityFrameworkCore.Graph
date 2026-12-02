namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Distinguishes local canonical components from canonical values reached through a host FK.</summary>
internal enum GraphEndpointBindingKind { Direct, PrincipalJoin }
