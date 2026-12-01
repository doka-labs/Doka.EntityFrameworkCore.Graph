namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Qualifies derived candidates against actual late-bound native source-eligibility inputs.</summary>
internal static class GraphDerivedReadEligibility
{
    /// <summary>Keeps ordinary filter-free graphs free of command preparation or runtime-input state.</summary>
    internal static ValueTask<bool> CanUseAsync(
        GraphBinding binding,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        var sources = binding.Descriptor.Sources;

        // WHY: Keep ordered index access to stop at the first structural source requiring native inspection.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < sources.Count; index++)
        {
            if (Structural(sources[index])
                && NeedsInspection(sources[index]))
            {
                return InspectAsync(binding, execution, cancellationToken);
            }
        }

        return new ValueTask<bool>(true);
    }

    private static async ValueTask<bool> InspectAsync(
        GraphBinding binding,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        var sources = binding.Descriptor.Sources;

        // WHY: Keep ordered index access to inspect frozen source bindings in their existing order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < sources.Count; index++)
        {
            var source = sources[index];

            if (!Structural(source)
                || !NeedsInspection(source))
            {
                continue;
            }

            execution.Checkpoint(cancellationToken);

            var eligible = await InspectSourceAsync(binding.Context, source, cancellationToken)
                .ConfigureAwait(false);

            execution.Checkpoint(cancellationToken);

            if (!eligible)
            {
                return false;
            }
        }

        return true;
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Prepares, but never executes, the actual provider query and discards every borrowed input.</summary>
    private static async ValueTask<bool> InspectSourceAsync(
        DbContext context,
        GraphSourceDescriptor source,
        CancellationToken cancellationToken
    )
    {
        // WHY: Graph identity has already been qualified separately. Omitting its operand here
        // prevents a graph-key parameter from masquerading as contextual eligibility evidence.
        cancellationToken.ThrowIfCancellationRequested();
        var root = GraphRelationalSourceQuery.Root(context, source.Metadata);
        var row = Expression.Parameter(root.ElementType, "derivedEligibility");

        // WHY: Keep ordered index access to apply source filters in their stored role order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < source.Roles.Count; index++)
        {
            if (source.Roles[index] is { Kind: GraphRoleKind.SourceFilter, Expression: { } filter })
            {
                root = GraphRelationalSourceQuery.Where(
                    root,
                    Expression.Lambda(GraphRelationalProjection.Apply(filter, row), row));
            }
        }

        List<Expression> cells =
        [
            Expression.Convert(Expression.Constant(1), typeof(object)),

            // WHY: Retain one real mapped coordinate so EF cannot fold the entire transport into
            // a client constant array and erase the native source whose eligibility is being proved.
            Expression.Convert(
                GraphRelationalProjection.Property(
                    row,
                    GraphRelationalSourceQuery
                        .Locator(source)[0]),
                typeof(object)),
        ];

        AddJoinedKey(cells, source.GraphKey, row);
        AddJoinedKey(cells, source.Key, row);
        AddJoinedKey(cells, source.SourceKey, row);
        AddJoinedKey(cells, source.TargetKey, row);
        var query = GraphRelationalSourceQuery
            .Select<object?[]>(
                root,
                Expression.Lambda(Expression.NewArrayInit(typeof(object), cells), row))
            .TagWith(GraphRelationalInputProjection.Tag);

        DbCommand? command = null;
        Exception? failure = null;
        var eligible = false;

        try
        {
            using var capture = new GraphRelationalInputProjectionCapture(context);
            command = query.CreateDbCommand();
            var layout = capture.Require(cells.Count);
            eligible = layout.RepeatableNativeEvaluation && !capture.HasRuntimeInputs;
        }
        catch (GraphQueryException rejected) when (rejected.Reason is
            GraphQueryFailureReason.UnsupportedCombination or GraphQueryFailureReason.QualificationUndetermined)
        {
            // WHY: An unproved optimization consumes the authoritative source. It does not
            // turn the ordinary supported graph request into a new mapping restriction.
            eligible = false;
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(command, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);

        return eligible;
    }

    private static bool NeedsInspection(
        GraphSourceDescriptor source
    )
    {
        if (HasFilters(source.Metadata))
        {
            return true;
        }

        // WHY: Keep ordered index access to stop at the first role requiring native inspection.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < source.Roles.Count; index++)
        {
            if (source.Roles[index].Kind is GraphRoleKind.SourceFilter)
            {
                return true;
            }
        }

        return JoinedFilters(source.Metadata.Model, source.GraphKey)
            || JoinedFilters(source.Metadata.Model, source.Key)
            || JoinedFilters(source.Metadata.Model, source.SourceKey)
            || JoinedFilters(source.Metadata.Model, source.TargetKey);
    }

    private static bool JoinedFilters(
        IModel model,
        GraphKeyDescriptor? key
    ) => key is { BindingKind: GraphEndpointBindingKind.PrincipalJoin, PrincipalEntityName: { } name }
        && model.FindEntityType(name) is { } principal
        && HasFilters(principal);

    private static bool HasFilters(
        IEntityType metadata
    )
    {
        for (var type = metadata; type is not null; type = type.BaseType)
        {
            // WHY: Stop at the first declared filter while walking the actual metadata inheritance chain.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var _ in type.GetDeclaredQueryFilters())
            {
                return true;
            }
        }

        return false;
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static void AddJoinedKey(
        List<Expression> cells,
        GraphKeyDescriptor? key,
        Expression row
    )
    {
        if (key?.BindingKind is not GraphEndpointBindingKind.PrincipalJoin)
        {
            return;
        }

        // WHY: Joined identity coordinates force the same principal eligibility expansion used
        // by the real read; an unrelated constant projection alone could omit those EF filters.
        for (var index = 0; index < key.Components.Count; index++)
        {
            cells.Add(Expression.Convert(GraphRelationalProjection.Component(key, index, row), typeof(object)));
        }
    }

    private static bool Structural(
        GraphSourceDescriptor source
    ) => source.Kind is GraphSourceKind.Instance
        or GraphSourceKind.Node
        or GraphSourceKind.HostNode
        or GraphSourceKind.Edge;
}
