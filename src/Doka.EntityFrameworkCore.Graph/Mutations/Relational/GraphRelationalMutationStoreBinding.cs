namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Captures one actual Host-save graph definition and its complete instance operand.</summary>
internal sealed record GraphRelationalMutationStoreBinding(
    GraphBinding Binding,
    GraphInstanceKey GraphKey
);
