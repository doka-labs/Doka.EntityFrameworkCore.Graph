namespace Doka.Graph.Tests;

/// <summary>Verifies raw-domain validation, exact conflict semantics and immutable prepared normal forms.</summary>
public sealed partial class GraphDurationProfileTests
{
    private sealed record UnknownSection(

        // WHY: The parameter feeds the GraphDurationSection base, which owns the Domain value.
        // ReSharper disable once NotAccessedPositionalProperty.Local
        GraphTimeWindow Domain
    ) : GraphDurationSection(Domain);
}
