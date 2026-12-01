namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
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
        var binding = stored.Binding;
        var retained = Retained(
            scope,
            binding,
            page,
            ordinal,
            forward,
            reverse,
            cancellationToken);

        frame.Execution.Retain(retained);
        MySqlGraphPrivateProofOwnerRead? owner = null;

        try
        {
            owner = new MySqlGraphPrivateProofOwnerRead(scope, page, ordinal, retained);
            var first = await owner
                .TupleAsync(features, stored, domains, !forward, observed, cancellationToken)
                .ConfigureAwait(false);

            var second = forward && reverse
                ? await owner
                    .TupleAsync(features, stored, domains, true, observed, cancellationToken)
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
    }

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
    // as object.
    private async ValueTask<object?[]> TupleAsync(
        MySqlGraphFeatureSource features,
        MySqlGraphWriteProtection.PrivateProofSource stored,
        MySqlGraphPrivateProofDomains domains,
        bool reversed,
        Func<GraphSourceDescriptor, GraphKeyDescriptor, MySqlGraphObservedRelation> observed,
        CancellationToken cancellationToken
    )
    {
        var frame = _frame;
        var binding = stored.Binding;
        var tuple = new object?[binding.Address.Count];

        for (var coordinate = 0; coordinate < tuple.Length; coordinate++)
        {
            frame.Execution.Checkpoint(cancellationToken);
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

                if (ReferenceEquals(domains.Source(projection), _ownerPage.Source))
                {
                    operand = _ownerPage.NativePage.ProviderOperand(_ordinal, relation.Origin);
                }
                else
                {
                    var principal = await MySqlGraphPrivateProofPrincipalRead
                        .OpenObservedAsync(
                            _scope,
                            features,
                            binding,
                            _ownerPage,
                            _ordinal,
                            coordinate,
                            0,
                            reversed,
                            observed,
                            cancellationToken)
                        .ConfigureAwait(false);

                    Adopt(principal);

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
                tuple[coordinate] = LiteralPoint(binding, projection, coordinate);
            }
        }

        return tuple;
    }

    private static long Retained(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        GraphPrivateProofSchema.Binding binding,
        MySqlGraphWriteProtection.CurrentPage page,
        int ordinal,
        bool forward,
        bool reverse,
        CancellationToken cancellationToken
    )
    {
        scope.Protection.Frame.Validate(cancellationToken);
        page.RequireRow(scope, page[ordinal]);

        if ((!forward && !reverse)
            || !ReferenceEquals(binding.Owner, page.Source))
        {
            throw Invalid("The native private point requires a complete legal actual owner orientation.");
        }

        return checked(1L
            + binding.Address.Count
            * (forward && reverse
                ? 2L
                : 1L));
    }

    private void Adopt(
        MySqlGraphPrivateProofPrincipalRead principal
    )
    {
        try
        {
            _principals.Add(principal);
        }
        catch (Exception primary)
        {
            var cleanup = GraphReadCleanup.Capture(principal, null);
            GraphReadCleanup.Throw(
                cleanup is null
                    ? primary
                    : MySqlGraphMutationCleanup.Append(_frame.Boundary, primary, cleanup));

            throw;
        }
    }

    // WHY: A literal coordinate carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    private static object LiteralPoint(
        GraphPrivateProofSchema.Binding binding,
        GraphPrivateProofSchema.AddressProjection projection,
        int coordinate
    )
    {
        var value = projection.Origin is GraphPrivateProofSchema.LiteralOrigin literal
            ? literal.Literal.Value
            : projection.Component?.Literal?.Value;

        return MySqlGraphProjection.Snapshot(binding.Address[coordinate], value)
            ?? throw Invalid("The declared virtual private coordinate has no complete literal value.");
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
