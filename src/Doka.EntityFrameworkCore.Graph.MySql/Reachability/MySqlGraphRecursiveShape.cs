namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Retains only the actual flat source metadata consumed by the narrow native recursion.</summary>
internal sealed record MySqlGraphRecursiveShape(
    GraphSourceDescriptor Node,
    GraphSourceDescriptor Edge,
    GraphSourceDescriptor? Instance
);
