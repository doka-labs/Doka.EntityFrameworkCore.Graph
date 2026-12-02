namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains the selected SQL ordering or proven managed scalar comparison of one component.</summary>
internal sealed record GraphNodeIndexOrderComponent(
    GraphNodeIndexOrderKind Kind,
    GraphSupport Support
);
