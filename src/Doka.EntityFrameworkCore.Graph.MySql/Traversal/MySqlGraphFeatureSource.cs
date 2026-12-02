namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>
/// Projects selected feature values through actual protected roots and complete native owner relations.
/// </summary>
/// <remarks>
/// The same IO component serves maintenance and future weighted or temporal consumers. It owns no
/// numeric, calendar, normalization or writer policy, and never materializes a Host entity.
/// </remarks>
internal sealed partial class MySqlGraphFeatureSource : IDisposable
{
    private readonly MySqlGraphMutationBoundary _cleanupBoundary;
    private readonly GraphExecutionScope _cleanupExecution;
    private readonly List<Cursor> _cursors = [];
    private readonly Dictionary<GraphSourceDescriptor, IReadOnlyList<GraphSourceDescriptor>> _owners = [];
    private readonly Dictionary<GraphSourceDescriptor, MySqlGraphWriteProtection.CurrentSource> _roots = [];
    private readonly MySqlGraphWriteProtection.MaintenanceScope _scope;
    private bool _disposed;

    internal MySqlGraphFeatureSource(
        MySqlGraphWriteProtection.MaintenanceScope scope
    )
    {
        _scope = scope;
        var frame = scope.Protection.Frame;

        // WHY: Cleanup must still release its actual owners after cancellation revokes forward scope access.
        _cleanupBoundary = frame.Boundary;
        _cleanupExecution = frame.Execution;
    }

    public void Dispose() => GraphReadCleanup.Throw(Release(null));

    /// <summary>
    /// Selects the finite declared value-source and owner/principal closure before protection acquisition.
    /// </summary>
    /// <remarks>
    /// This is metadata selection, not proof authority. Every returned source still requires its own
    /// actual protected read, including independent predicate dependencies qualified by the guard.
    /// </remarks>
    internal static IReadOnlyList<GraphSourceDescriptor> RequiredSources(
        GraphModelDescriptor descriptor
    )
    {
        List<GraphSourceDescriptor>? roots = null;

        // WHY: RequiredSources appends descriptor.Sources entries directly in their existing traversal order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < descriptor.Sources.Count; index++)
        {
            var source = descriptor.Sources[index];

            if (HasValues(source))
            {
                roots ??= [];
                roots.Add(source);
            }
        }

        return roots is null
            ? Array.Empty<GraphSourceDescriptor>()
            : GraphSourceScope.RequiredSources(descriptor, roots);
    }

    /// <summary>Names actual selected value roles, excluding write declarations and query-only metadata.</summary>
    internal static bool HasValues(
        GraphSourceDescriptor source
    ) => GraphRelationalConfiguredValues.HasValues(source);

    /// <summary>Opens a bounded scan over actual root chunks, including opaque simple-owner chains.</summary>
    internal Cursor Open(
        GraphSourceDescriptor source
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        return new Cursor(this, source);
    }

    private MySqlGraphWriteProtection.CurrentSource OpenRoot(
        GraphSourceDescriptor source
    )
    {
        return _scope.OpenFeatureSource(
            source,
            MySqlGraphWriteProtection.MaintenanceScope.RequiredProperties(source),
            Participation(source));
    }

    private Exception? ReleaseSource(
        MySqlGraphWriteProtection.CurrentSource? source,
        Exception? primary
    )
    {
        if (source is null)
        {
            return primary;
        }

        var failure = source.Release(primary, _cleanupBoundary);
        _scope.RemoveSource(source);

        return failure;
    }

    /// <summary>Attempts every actual root cleanup while preserving the primary operation failure.</summary>
    internal Exception? Release(
        Exception? primary
    )
    {
        if (_disposed)
        {
            return primary;
        }

        _disposed = true;
        var failure = primary;

        while (_cursors.Count != 0)
        {
            failure = _cursors[0]
                .Release(failure);
        }

        foreach (var root in _roots.Values)
        {
            failure = root.Release(failure, _cleanupBoundary);
            _scope.RemoveSource(root);
        }

        failure = MySqlGraphMutationCleanup.Release(
            _cleanupBoundary,
            _cleanupExecution,
            _roots.Count + _owners.Count,
            failure);

        _roots.Clear();
        _owners.Clear();

        return failure;
    }

    private readonly record struct CanonicalParents(
        MySqlGraphWriteProtection.CurrentSource? Source,
        MySqlGraphNativeReadDependency Dependency
    );

    private readonly record struct EndpointValue(
        object? Value,
        CanonicalParents Parents
    );

    private readonly record struct OwnedPredicate(
        Expression Predicate,
        CanonicalParents Parents
    );
}
