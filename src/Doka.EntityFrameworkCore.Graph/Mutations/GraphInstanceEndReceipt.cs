namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reports explicit instance end without implying an outer Host commit.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
/// <param name="Graph">The complete ended instance identity.</param>
[PublicAPI]
public sealed record GraphInstanceEndReceipt<TGraphKey>(GraphReference<TGraphKey> Graph)
    where TGraphKey : notnull;
