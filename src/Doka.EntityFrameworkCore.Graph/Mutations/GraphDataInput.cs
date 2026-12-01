namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains optional typed creation data separately from structural input.</summary>
/// <typeparam name="TInput">The structural input type.</typeparam>
/// <typeparam name="TData">The mapped data type.</typeparam>
/// <param name="Input">The structural input.</param>
/// <param name="Data">Explicit data presence, including nullable null and default values.</param>
[PublicAPI]
public sealed record GraphDataInput<TInput, TData>(
    TInput Input,
    GraphValue<TData> Data = default
);
