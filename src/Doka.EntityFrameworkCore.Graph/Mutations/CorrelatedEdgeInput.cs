namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains caller correlation with one exact independent creation input.</summary>
/// <typeparam name="TInput">The structural input type.</typeparam>
/// <typeparam name="TCorrelation">The caller correlation type.</typeparam>
/// <param name="Correlation">The exact caller correlation.</param>
/// <param name="Input">The associated creation input.</param>
[PublicAPI]
public sealed record CorrelatedEdgeInput<TInput, TCorrelation>(
    TCorrelation Correlation,
    TInput Input
)
    where TCorrelation : notnull;
