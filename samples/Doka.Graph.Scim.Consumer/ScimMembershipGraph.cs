namespace Doka.Graph.Scim.Consumer;

/// <summary>Selects the membership graph without changing Host entity inheritance.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimMembershipGraph : GraphAccess<Guid, ScimResourceKey>;
