namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies a configured derived structure independently of executable SQL.</summary>
/// <param name="Name">The logical identity of the derived structure.</param>
[PublicAPI]
public sealed record GraphDerivedStructure(string Name);
