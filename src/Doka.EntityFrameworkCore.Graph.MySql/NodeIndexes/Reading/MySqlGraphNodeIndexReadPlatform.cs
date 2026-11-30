namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Adapts existing native session, seek, and canonical comparison to optional index source reads.</summary>
internal sealed class MySqlGraphNodeIndexReadPlatform : GraphRelationalReadPlatform
{
    internal static readonly MySqlGraphNodeIndexReadPlatform Instance = new();

    internal override GraphRelationalWorkspaceDialect WorkspaceDialect => MySqlGraphNodeIndexWorkspaceDialect.Instance;

    internal override ValueTask<GraphRelationalReadSession> OpenSessionAsync(
        GraphBinding binding,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    ) => MySqlGraphNodeIndexReadSession.OpenAsync(binding, execution, cancellationToken);

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    internal override IQueryable SeekAfter(
        DbContext context,
        IQueryable root,
        GraphSourceDescriptor source,
        IReadOnlyList<IProperty> locator,
        IReadOnlyList<object?> last
    ) => GraphRelationalSeek.After(root, source, locator, last, context);

    internal override IEqualityComparer<T> CanonicalComparer<T>(
        GraphKeyDescriptor key
    ) => MySqlGraphCanonicalComparer<T>.Get(key);
}

internal sealed partial class MySqlGraphQueryExecutor : IGraphNodeIndexReadExecutor
{
    /// <inheritdoc />
    GraphRelationalReadPlatform IGraphNodeIndexReadExecutor.NodeIndexPlatform => MySqlGraphNodeIndexReadPlatform
        .Instance;
}
