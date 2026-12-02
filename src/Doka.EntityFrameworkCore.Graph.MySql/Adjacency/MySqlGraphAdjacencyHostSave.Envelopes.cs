namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphAdjacencyHostSave
{
    private async ValueTask<Envelope> EnvelopeAsync(
        GraphBinding binding,
        GraphInstanceKey key,
        MySqlGraphNativeProofGuard? guard,
        CancellationToken cancellationToken
    )
    {
        var selected = binding
            .Descriptor
            .Sources
            .Select(source => source.GraphKey)
            .FirstOrDefault(value => value is not null);

        var parts = selected is null
            ? [(byte)1]
            : MySqlGraphProjection.Split(selected, key);

        // WHY: Search the captured envelopes for the same binding before preparing another scope.
        if (FindEnvelope(binding, selected, parts) is { } captured)
        {
            return captured;
        }

        var pendingInstance = MySqlGraphPendingInstance.Capture(_plan, binding, key);
        var protection = await MySqlGraphWriteProtection
            .HostAsync(
                _scope,
                binding,
                key,
                this,
                binding.Descriptor.HostReadProofs.Count != 0
                    ? guard
                    : null,
                pendingInstance,
                cancellationToken)
            .ConfigureAwait(false);

        var adopted = false;
        var reserved = false;
        Exception? primaryFailure = null;

        try
        {
            // WHY: Reuse a matching captured graph envelope before constructing another adjacency owner.
            if (FindEnvelope(binding, selected, protection.HostScopeValues) is { } existing)
            {
                return existing;
            }

            if (_beforeComplete)
            {
                throw Invalid("The persisted Host effect entered a graph domain outside its native before envelope.");
            }

            Retain(1);
            reserved = true;

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            var envelope = new Envelope(binding, protection.HostScopeValues.ToArray(), protection)
            {
                VerifyInstance = pendingInstance is not null,
            };

            _envelopes.Add(envelope);
            adopted = true;

            return envelope;
        }
        catch (Exception primary)
        {
            primaryFailure = primary;
            _scope.Boundary.RecordPrimary(primary);

            throw;
        }
        finally
        {
            if (!adopted)
            {
                ReleaseUnadopted(protection, reserved, primaryFailure);
            }
        }
    }

    private Envelope? FindEnvelope(
        GraphBinding binding,
        GraphKeyDescriptor? selected,
        IReadOnlyList<object?> parts
    )
    {
        foreach (var existing in _envelopes)
        {
            if (ReferenceEquals(existing.Binding, binding)
                && ExactParts(selected, existing.Parts, parts))
            {
                return existing;
            }
        }

        return null;
    }

    private void ReleaseUnadopted(
        MySqlGraphWriteProtection protection,
        bool reserved,
        Exception? primaryFailure
    )
    {
        // WHY: HostAsync already owns charged native witnesses. A budget/allocation
        // failure during publication must not leave that owner outside the cleanup list.
        var failure = GraphReadCleanup.Capture(protection, primaryFailure);

        if (reserved)
        {
            _reserved--;
            failure = MySqlGraphMutationCleanup.Release(_scope.Boundary, _scope.Execution, 1, failure);
        }

        if (!ReferenceEquals(failure, primaryFailure))
        {
            GraphReadCleanup.Throw(failure);
        }
    }

    private async Task CaptureOriginalAsync(
        Envelope envelope,
        GraphSourceDescriptor source,
        Dictionary<IProperty, object?> address,
        CancellationToken cancellationToken
    )
    {
        var row = await envelope
            .Protection
            .CaptureHostPointAsync(source, address, before: true, cancellationToken)
            .ConfigureAwait(false);

        if (row is null)
        {
            return;
        }

        Retain(2);
        var identity = RowIdentity.Create(envelope, source, row);

        if (envelope.Before.Add(identity))
        {
            _originals.Add(new Original(envelope, row, address));

            if (_captureDirect)
            {
                var before = await MySqlGraphEdgeWriter
                    .CaptureHostBeforeAsync(
                        envelope.Protection,
                        row,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (before is not null)
                {
                    Retain(1);
                    (envelope.DirectBefore ??= []).Add(identity, before);
                }
            }
        }
        else
        {
            Release(2);
        }
    }

    private async Task PutCurrentAsync(
        Envelope envelope,
        GraphSourceDescriptor source,
        Dictionary<IProperty, object?> address,
        HashSet<RowIdentity> stored,
        CancellationToken cancellationToken
    )
    {
        var row = await envelope
            .Protection
            .CaptureHostPointAsync(source, address, before: false, cancellationToken)
            .ConfigureAwait(false);

        if (row is null)
        {
            return;
        }

        Retain(1);

        var identity = RowIdentity.Create(envelope, source, row);

        if (stored.Add(identity))
        {
            // WHY: Endpoint resolution revalidates final participation. A node withdrawal with
            // surviving originals rejects the Host unit; it is not an implicit Detach operation.
            if (envelope.Binding.Descriptor.Adjacency is not null)
            {
                await MySqlGraphAdjacencyStore
                    .PutOriginalAsync(
                        envelope.Protection,
                        source,
                        row.Root,
                        row.Values,
                        cancellationToken,
                        republish: true)
                    .ConfigureAwait(false);
            }

            if (_captureDirect)
            {
                await MySqlGraphEdgeWriter
                    .PublishHostChangeAsync(
                        envelope.Protection,
                        envelope.DirectBefore?.GetValueOrDefault(identity),
                        row,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        else
        {
            Release(1);
        }
    }
}
