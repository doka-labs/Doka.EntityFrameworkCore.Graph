namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphObservedRelation
{
    /// <summary>Consumes real canonical pages to EOF before publishing any staged population.</summary>
    internal static async ValueTask<MySqlGraphObservedRelation> BuildAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        MySqlGraphWriteProtection.CanonicalPrincipalRead purpose,
        int roleOrdinal,
        MySqlGraphObservedRelations owner,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(roleOrdinal);
        var protection = scope.Protection;
        var frame = protection.Frame;
        purpose.ValidateOwner(protection);
        var layout = GraphWorksetDescriptor.ObservedLayout(protection.Descriptor, purpose.Dependent, purpose.Endpoint);
        var retained = Retained(layout);

        frame.Execution.Retain(retained);
        MySqlGraphObservedRelation? relation = null;
        MySqlGraphWriteProtection.CurrentSource? current = null;
        Exception? failure = null;

        try
        {
            relation = new MySqlGraphObservedRelation(scope, purpose, layout, retained);
            owner.RegisterBuilding(scope, relation);
            current = scope.OpenCanonicalPrincipal(purpose, PrimaryOrigins(layout));

            while (true)
            {
                using var page = await current
                    .ReadAsync(relation.PageSize(), cancellationToken)
                    .ConfigureAwait(false);

                if (page is null)
                {
                    break;
                }

                if (relation._domains is null)
                {
                    await relation
                        .CreateStorageAsync(roleOrdinal, cancellationToken)
                        .ConfigureAwait(false);
                }

                var target = relation.BeginCopy(page, cancellationToken);
                await page
                    .CopyObservedAsync(target, cancellationToken)
                    .ConfigureAwait(false);

                target.Finish(cancellationToken);
            }

            current.RequireCanonicalCurrent();
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = Released(frame, current, failure);

        if (failure is null)
        {
            try
            {
                relation!.RequireBuilding();
                relation._published = true;

                return relation;
            }
            catch (Exception primary)
            {
                failure = primary;
            }
        }

        if (relation is null)
        {
            failure = MySqlGraphMutationCleanup.Release(frame.Boundary, frame.Execution, retained, failure);
        }
        else
        {
            var cleanup = await GraphReadCleanup
                .CaptureAsync(relation, null)
                .ConfigureAwait(false);

            if (cleanup is not null)
            {
                failure = MySqlGraphMutationCleanup.Append(frame.Boundary, failure, cleanup);
            }
        }

        GraphReadCleanup.Throw(failure);

        throw Invalid("The observed relation did not complete its actual canonical population.");
    }

    private static long Retained(
        GraphObservedRelationLayout layout
    ) => checked(1L
        + layout.Fields.Count
        + layout.PrimaryKey.Count
        + layout.PrincipalKey.Count
        + layout.CanonicalKey.Count);

    private static IProperty[] PrimaryOrigins(
        GraphObservedRelationLayout layout
    ) => layout
        .PrimaryKey
        .Select(index => layout.Fields[index].Origin)
        .ToArray();

    private static Exception? Released(
        MySqlGraphMutationScope frame,
        IDisposable? resource,
        Exception? failure
    )
    {
        var cleanup = GraphReadCleanup.Capture(resource, null);

        return cleanup is null
            ? failure
            : MySqlGraphMutationCleanup.Append(frame.Boundary, failure, cleanup);
    }

    private async Task CreateStorageAsync(
        int roleOrdinal,
        CancellationToken cancellationToken
    )
    {
        var protection = _scope.Protection;
        RequireBuilding();
        await protection
            .EnsureSourceLocatorAsync(Layout.Source, cancellationToken)
            .ConfigureAwait(false);

        using (var observation = Frame.BeginNativeScalarObservation(cancellationToken))
        {
            _sourceColumns = await MySqlGraphNativeColumnFacts
                .ReadProtectedAsync(
                    Frame,
                    observation,
                    Binding,
                    Layout.Source,
                    protection.RequireSourceLocator(Layout.Source),
                    Layout
                        .Fields
                        .Select(field => field.Origin)
                        .ToArray(),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (Binding.Descriptor.Workset.IsInstalled)
        {
            var storage = Binding.Descriptor.Workset.InstalledObserved(Layout);
            _installed = await MySqlGraphInstalledObservedClaim
                .CreatePendingAsync(
                    Frame,
                    Binding,
                    storage,
                    OperationId,
                    cancellationToken)
                .ConfigureAwait(false);

            _domains = await MySqlGraphNativeColumnFacts
                .StageDomains
                .CreateInstalledAsync(
                    Frame,
                    Binding,
                    Layout,
                    _sourceColumns,
                    _installed,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            var context = await MySqlGraphWorksetContext
                .BorrowAsync(Frame, Binding, cancellationToken)
                .ConfigureAwait(false);

            Frame.Execution.Retain(2);
            _workspaceRecords = true;
            _workspace = new MySqlGraphTemporaryWorkspace(context);
            _domains = await MySqlGraphNativeColumnFacts
                .StageDomains
                .CreateTemporaryAsync(
                    Frame,
                    Binding,
                    Layout,
                    _sourceColumns,
                    _workspace,
                    "o" + roleOrdinal.ToString("X", CultureInfo.InvariantCulture),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        RequireBuilding();
    }

    private CopyTarget BeginCopy(
        MySqlGraphWriteProtection.CurrentPage page,
        CancellationToken cancellationToken
    )
    {
        RequireBuilding();
        Frame.Validate(cancellationToken);

        if (_pending is not null
            || _domains is null
            || page.Count == 0
            || !ReferenceEquals(page.Source, Layout.Source))
        {
            throw Invalid("The observed copy requires one actual nonempty canonical page and qualified target.");
        }

        var first = checked(_count + 1);
        _ = checked(_count + page.Count);
        page.RequireCanonicalPurpose(Purpose);
        Frame.Execution.Retain(checked(1L + page.Count));

        try
        {
            _pending = new CopyTarget(this, page, first);
            _reservedRows = checked(_reservedRows + page.Count);

            return _pending;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(
                MySqlGraphMutationCleanup.Release(
                    Frame.Boundary,
                    Frame.Execution,
                    checked(1L + page.Count),
                    primary));

            throw;
        }
    }

    private int PageSize() => Frame.Execution.RemainingRetainedRecords is { } remaining
        ? (int)Math.Max(
            1,
            Math.Min(
                MySqlGraphAdjacencyValidation.BatchSize,
                (remaining - 4) / checked(4L + 2L * Layout.PrimaryKey.Count)))
        : MySqlGraphAdjacencyValidation.BatchSize;

    private void RequireBuilding()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Purpose.ValidateOwner(_scope.Protection);

        if (!ReferenceEquals(Binding, Purpose.Binding)
            || !ReferenceEquals(Layout.Source, Purpose.Source))
        {
            throw Invalid("The observed relation lost its actual canonical purpose or captured binding.");
        }

        _sourceColumns?.RequireCurrent(Frame);
        _domains?.RequireCurrent(Frame, Binding, _domains.Table, Layout);
    }

    /// <summary>Requires the published immutable role, native domains and original protection lifetime.</summary>
    internal void RequireCurrent(
        MySqlGraphMutationScope frame,
        GraphModelDescriptor definition
    )
    {
        RequireBuilding();

        if (!_published
            || _pending is not null
            || !ReferenceEquals(frame, Frame)
            || !ReferenceEquals(definition, Binding.Descriptor))
        {
            throw Invalid("The observed population is unpublished or belongs to another frame or definition.");
        }
    }

    /// <summary>Rechecks the original captured header and predecessor proof without minting a new baseline.</summary>
    internal async Task ObserveCapturedAsync(
        CancellationToken cancellationToken
    )
    {
        RequireCurrent(Frame, Binding.Descriptor);
        if (_scope.IsCurrentReadback)
        {
            Purpose.ValidateOwner(_scope.Protection);
        }
        else
        {
            await Purpose
                .ObserveCapturedAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        RequireCurrent(Frame, Binding.Descriptor);
    }

    private Exception? Release(
        IDisposable? owner,
        Exception? failure
    )
    {
        var cleanup = GraphReadCleanup.Capture(owner, null);

        return cleanup is null
            ? failure
            : MySqlGraphMutationCleanup.Append(Frame.Boundary, failure, cleanup);
    }
}
