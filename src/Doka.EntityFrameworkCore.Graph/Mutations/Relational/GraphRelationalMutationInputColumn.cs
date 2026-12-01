namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes one exact typed staging cell, including its mapped native comparison origin.</summary>
internal sealed record GraphRelationalMutationInputColumn(
    string Name,
    RelationalTypeMapping Mapping,
    GraphSourceDescriptor? Source,
    IProperty? Property,
    GraphRelationalCoordinateFacts? NativeFacts = null
);
