namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphMutationGroup
{
    internal static async Task<TResult> RunCompositeAsync<TGraphKey, TResult>(
        GraphMutationBinding<TGraphKey> binding,
        Func<CancellationToken, Task<TResult>> work,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
    {
        if (Find(binding.HostBinding) is { } current)
        {
            current.RequireGraph(binding);
            current.ThrowIfFailed();

            var outermost = current._compositeDepth == 0;
            current._compositeDepth++;

            try
            {
                var result = await work(cancellationToken)
                    .ConfigureAwait(false);

                if (outermost)
                {
                    current._completed++;
                }

                return result;
            }
            catch (Exception failure)
            {
                current._failure ??= ExceptionDispatchInfo.Capture(failure);

                throw;
            }
            finally
            {
                current._compositeDepth--;
            }
        }

        return await MySqlGraphMutationBoundaryRunner
            .RunAsync(
                new CallbackUnit<TGraphKey, TResult>(binding, work, cancellationToken),
                cancellationToken)
            .ConfigureAwait(false);
    }

    internal static async Task HandAsync(
        GraphBinding binding,
        Func<CancellationToken, Task> consume,
        CancellationToken cancellationToken
    )
    {
        var group = Find(binding)
            ?? throw new InvalidOperationException("Correlated results require their actual mutation owner.");

        group.BeginHanding();
        Exception? failure = null;

        try
        {
            await consume(cancellationToken)
                .ConfigureAwait(false);

            group.Scope.Validate(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
            group._failure ??= ExceptionDispatchInfo.Capture(primary);
        }

        try
        {
            await group
                .EndHandingAsync()
                .ConfigureAwait(false);
        }
        catch (Exception cleanup)
        {
            if (failure is null)
            {
                failure = cleanup;
                group._failure ??= ExceptionDispatchInfo.Capture(cleanup);
            }
            else
            {
                group.Scope.Boundary.RecordCleanup(cleanup);
            }
        }

        GraphReadCleanup.Throw(failure);
    }

    // WHY: Returns the ValueTask of the IMySqlGraphDirectEffects contract unchanged.
    internal static ValueTask Record<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphMutationScope scope,
        GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey> change,
        CancellationToken operationCancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var group = BeginDirectRecord(scope, operationCancellationToken);

        return group.CaptureDirect
            ? (group._direct ?? throw new InvalidOperationException("The requested native direct relation is absent."))
            .RecordAsync(change with { OperationIndex = group._completed }, operationCancellationToken)
            : ValueTask.CompletedTask;
    }

    /// <summary>Resolves the operation index for one synchronous page of verified Host additions.</summary>
    internal static long BeginHostPage(
        MySqlGraphMutationScope scope,
        IMySqlGraphDirectEffects publisher,
        CancellationToken cancellationToken
    )
    {
        var group = BeginDirectRecord(scope, cancellationToken);

        if (!ReferenceEquals(group._direct, publisher))
        {
            throw new InvalidOperationException("The Host page must belong to its active direct publisher.");
        }

        return group._completed;
    }

    private static MySqlGraphMutationGroup BeginDirectRecord(
        MySqlGraphMutationScope scope,
        CancellationToken cancellationToken
    )
    {
        scope.Execution.Checkpoint(cancellationToken);

        var group = Find(scope.Binding)
            ?? throw new InvalidOperationException("A direct effect requires its actual mutation owner.");

        if (!ReferenceEquals(group.Scope, scope)
            || group._handing
            || group._closed)
        {
            throw new InvalidOperationException("A direct effect cannot escape its actual mutation frame.");
        }

        group._changed = true;

        return group;
    }

    internal static void MarkChanged(
        MySqlGraphMutationScope scope
    )
    {
        var group = Find(scope.Binding)
            ?? throw new InvalidOperationException("A graph effect requires its actual mutation owner.");

        group._changed = true;
    }

    internal void AttachDirect(
        IMySqlGraphDirectEffects direct
    )
    {
        if (!CaptureDirect
            || _direct is not null
            || !ReferenceEquals(direct.Scope, Scope))
        {
            throw new InvalidOperationException("The requested native direct relation belongs to another scope.");
        }

        _direct = direct;
    }

    internal void BeginHanding()
    {
        ThrowIfFailed();
        Scope.Validate(CancellationToken.None);

        if (_busy || _handing)
        {
            throw new InvalidOperationException("Await the current operation before consuming correlated results.");
        }

        _handing = true;
    }

    internal async Task EndHandingAsync()
    {
        _handing = false;

        if (_effectLifetime is { } lifetime)
        {
            try
            {
                await lifetime
                    .CloseAsync()
                    .ConfigureAwait(false);
            }
            finally
            {
                _effectLifetime = null;
            }
        }
    }

    internal void ValidateEffects(
        CancellationToken cancellationToken
    )
    {
        if (!_handing || _closed)
        {
            throw new ObjectDisposedException(
                "Graph mutation effects",
                "Borrowed effect sources expire when their consume callback ends.");
        }

        Scope.Validate(cancellationToken);
    }
}
