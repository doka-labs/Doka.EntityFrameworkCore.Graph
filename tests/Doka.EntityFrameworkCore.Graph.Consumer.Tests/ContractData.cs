namespace Doka.Graph.Consumer.Tests;

/// <summary>Defines the explicit creation and mutation payload independent of Host entity shape.</summary>
/// <param name="Label">The mapped description.</param>
/// <param name="Weight">The mapped numeric value.</param>
public sealed record ContractData(
    string Label,
    int Weight
);
