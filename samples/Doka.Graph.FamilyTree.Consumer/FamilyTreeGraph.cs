namespace Doka.Graph.FamilyTree.Consumer;

/// <summary>Declares graph access separately from the existing Person entity and its Host lifetime.</summary>
/// <remarks>Family and person IDs are plain Guid values; custom ID wrappers are optional.</remarks>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class FamilyTreeGraph : GraphAccess<Guid, Guid>;
