namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Owns mapped native operands for one owner while borrowing its actual source page.</summary>
internal sealed class MySqlGraphPrivateProofOwnerRead : IDisposable
{
    private readonly MySqlGraphMutationScope _frame;
    private readonly int _ordinal;
    private readonly MySqlGraphWriteProtection.CurrentPage _ownerPage;
    private readonly List<MySqlGraphPrivateProofPrincipalRead> _principals = [];
    private readonly long _retained;
    private readonly MySqlGraphWriteProtection.MaintenanceScope _scope;
    private bool _disposed;
    private MySqlGraphPhysicalSource.PointGroup? _group;

    private MySqlGraphPrivateProofOwnerRead(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        MySqlGraphWriteProtection.CurrentPage ownerPage,
        int ordinal,
        long retained
    )
    {
        _frame = scope.Protection.Frame;
        _scope = scope;
        _ownerPage = ownerPage;
        _ordinal = ordinal;
        _retained = retained;
    }

    internal MySqlGraphPhysicalSource.PointGroup Group
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _ownerPage.RequireRow(_scope, _ownerPage[_ordinal]);

            return _group ?? throw Invalid("The private owner point has not completed its native operands.");
        }
    }

    public void Dispose() => GraphReadCleanup.Throw(Release(null));

    /// <summary>Uses actual published principal populations for every required raw address projection.</summary>
    internal static async ValueTask<MySqlGraphPrivateProofOwnerRead> OpenObservedAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        MySqlGraphFeatureSource features,
        MySqlGraphWriteProtection.PrivateProofSource stored,
        MySqlGraphPrivateProofDomains domains,
        MySqlGraphWriteProtection.CurrentPage page,
        int ordinal,
        bool forward,
        bool reverse,
        Func<GraphSourceDescriptor, GraphKeyDescriptor, MySqlGraphObservedRelation> observed,
        CancellationToken cancellationToken
    )
    {
        var frame = scope.Protection.Frame;
        frame.Validate(cancellationToken);
        page.RequireRow(scope, page[ordinal]);
        var binding = stored.Binding;

        if ((!forward && !reverse)
            || !ReferenceEquals(binding.Owner, page.Source))
        {
            throw Invalid("The native private point requires a complete legal actual owner orientation.");
        }

        var retained = checked(1L
            + binding.Address.Count
            * (forward && reverse
                ? 2L
                : 1L));

        frame.Execution.Retain(retained);
        MySqlGraphPrivateProofOwnerRead? owner = null;

        try
        {
            owner = new MySqlGraphPrivateProofOwnerRead(scope, page, ordinal, retained);
            var first = await TupleAsync(owner, !forward, operationCancellationToken: cancellationToken)
                .ConfigureAwait(false);

            var second = forward && reverse
                ? await TupleAsync(owner, true, operationCancellationToken: cancellationToken)
                    .ConfigureAwait(false)
                : null;

            owner._group = new MySqlGraphPhysicalSource.PointGroup(first, second);

            return owner;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(
                owner is null
                    ? MySqlGraphMutationCleanup.Release(frame.Boundary, frame.Execution, retained, primary)
                    : owner.Release(primary));

            throw;
        }

        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        async ValueTask<object?[]> TupleAsync(
            MySqlGraphPrivateProofOwnerRead actualOwner,
            bool reversed,
            CancellationToken operationCancellationToken
        )
        {
            var tuple = new object?[binding.Address.Count];

            for (var coordinate = 0; coordinate < tuple.Length; coordinate++)
            {
                frame.Execution.Checkpoint(operationCancellationToken);
                frame.Execution.AcquireTransition();
                var projection = GraphPrivateProofSchema.Project(binding, coordinate, 0, reversed);
                var relation = domains.Relation(coordinate, 0, reversed);

                if (projection.Origin is GraphPrivateProofSchema.GraphOrigin)
                {
                    tuple[coordinate] = stored.PrefixPoint(binding.Address[coordinate]);
                }
                else if (relation is not null)
                {
                    MySqlGraphPhysicalSource.ProviderOperand operand;

                    if (ReferenceEquals(domains.Source(projection), page.Source))
                    {
                        operand = page.NativePage.ProviderOperand(ordinal, relation.Origin);
                    }
                    else
                    {
                        var principal = await MySqlGraphPrivateProofPrincipalRead
                            .OpenObservedAsync(
                                scope,
                                features,
                                binding,
                                page,
                                ordinal,
                                coordinate,
                                0,
                                reversed,
                                observed,
                                operationCancellationToken)
                            .ConfigureAwait(false);

                        try
                        {
                            actualOwner._principals.Add(principal);
                        }
                        catch (Exception primary)
                        {
                            var cleanup = GraphReadCleanup.Capture(principal, null);
                            GraphReadCleanup.Throw(
                                cleanup is null
                                    ? primary
                                    : MySqlGraphMutationCleanup.Append(frame.Boundary, primary, cleanup));

                            throw;
                        }

                        if (principal.Count != 1)
                        {
                            throw Invalid("The native principal no longer agrees with its unique address count.");
                        }

                        operand = principal.Operand();
                    }

                    if (operand.IsNull(frame))
                    {
                        throw Invalid("A complete native private address unexpectedly contains NULL.");
                    }

                    tuple[coordinate] = operand.Relate(frame, relation);
                }
                else
                {
                    var value = projection.Origin is GraphPrivateProofSchema.LiteralOrigin literal
                        ? literal.Literal.Value
                        : projection.Component?.Literal?.Value;

                    tuple[coordinate] = MySqlGraphProjection.Snapshot(binding.Address[coordinate], value)
                        ?? throw Invalid("The declared virtual private coordinate has no complete literal value.");
                }
            }

            return tuple;
        }
    }

    private Exception? Release(
        Exception? failure
    )
    {
        if (_disposed)
        {
            return failure;
        }

        _disposed = true;
        _group = null;

        for (var index = _principals.Count - 1; index >= 0; index--)
        {
            var cleanup = GraphReadCleanup.Capture(_principals[index], null);

            if (cleanup is not null)
            {
                failure = MySqlGraphMutationCleanup.Append(_frame.Boundary, failure, cleanup);
            }
        }

        _principals.Clear();

        return MySqlGraphMutationCleanup.Release(_frame.Boundary, _frame.Execution, _retained, failure);
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
