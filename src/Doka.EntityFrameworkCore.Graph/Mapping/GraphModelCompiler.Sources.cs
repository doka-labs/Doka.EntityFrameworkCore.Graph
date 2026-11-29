namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphModelCompiler
{
    private static void BindSource(
        IConventionModel model,
        GraphBoundDefinition definition,
        GraphBoundSource source,
        List<GraphBoundSource> sources
    )
    {
        source.GraphKey ??= BindKey(source, source.Declaration.GraphKey);
        source.PrivateProofs = GraphModelValidator.PrivateProof(
            source.Declaration.PrivateProofs,
            source.Declaration.Version,
            source.Declaration.Incarnation);

        AddSelection(source, GraphRoleKind.Version, source.Declaration.Version);
        AddSelection(source, GraphRoleKind.Incarnation, source.Declaration.Incarnation);

        // WHY: Keep ordered index access to bind declarations in their stored projection and assignment order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var predicateIndex = 0; predicateIndex < source.Declaration.SourcePredicates.Count; predicateIndex++)
        {
            var predicate = source.Declaration.SourcePredicates[predicateIndex];

            AddExpression(source, GraphRoleKind.SourceFilter, predicate, typeof(bool));
        }

        if (source.Declaration.Node is { } node)
        {
            BindNode(model, definition, source, node, sources);
        }

        if (source.Declaration.Edge is { } edge)
        {
            BindEdge(model, definition, source, edge, sources);
        }

        BindAuxiliaryRoles(model, definition, source, sources);

        foreach (var data in source.Declaration.Data.OrderBy(item => item.Name, StringComparer.Ordinal))
        {
            // WHY: Keep ordered index access to bind declarations in their stored projection and assignment order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var assignmentIndex = 0; assignmentIndex < data.Assignments.Count; assignmentIndex++)
            {
                var assignment = data.Assignments[assignmentIndex];

                GraphModelValidator.ValidateCapture(assignment.Input);
                var destination = BindProperty(source, assignment.Destination);
                source.Roles.Add(
                    new GraphBoundRole(
                        GraphRoleKind.DataAssignment,
                        [destination],
                        data.Name,
                        assignment.Input,
                        ValueType: data.DataType,
                        Constant: Constant(assignment.Constant),
                        Flags: assignment.IsOptional
                            ? GraphRoleFlags.Optional
                            : 0));
            }
        }
    }

    /// <summary>Binds the owner and value roles of temporal auxiliary rows after their parent source exists.</summary>
    private static void BindAuxiliaryRoles(
        IConventionModel model,
        GraphBoundDefinition definition,
        GraphBoundSource source,
        List<GraphBoundSource> sources
    )
    {
        if (source.Declaration.Window is { } window)
        {
            AddSelection(source, GraphRoleKind.WindowNodeOwner, window.NodeKey, related: source.Owner);
            AddSelection(source, GraphRoleKind.WindowEdgeOwner, window.EdgeKey, related: source.Owner);
            AddSelection(source, GraphRoleKind.WindowRuleOwner, window.RuleKey, related: source.Owner);
            AddSelection(source, GraphRoleKind.ValidityStart, window.Start);
            AddSelection(source, GraphRoleKind.ValidityEnd, window.End);
        }

        if (source.Declaration.Recurrence is { } recurrence)
        {
            AddSelection(source, GraphRoleKind.RecurrenceNodeOwner, recurrence.NodeKey, related: source.Owner);
            AddSelection(source, GraphRoleKind.RecurrenceEdgeOwner, recurrence.EdgeKey, related: source.Owner);
            AddSelection(source, GraphRoleKind.RecurrenceRuleKey, recurrence.RuleKey);
            AddExpression(source, GraphRoleKind.RecurrenceRead, recurrence.Read, typeof(GraphRecurrence));

            if (recurrence.ClearDeleteRow)
            {
                source.Roles.Add(
                    new GraphBoundRole(
                        GraphRoleKind.RecurrenceClear,
                        [],
                        Flags: GraphRoleFlags.DeleteOnClear));
            }

            // WHY: Keep ordered index access to bind declarations in their stored projection and assignment order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var assignmentIndex = 0; assignmentIndex < recurrence.ClearAssignments.Count; assignmentIndex++)
            {
                var assignment = recurrence.ClearAssignments[assignmentIndex];

                var destination = BindProperty(source, assignment.Destination);
                source.Roles.Add(
                    new GraphBoundRole(
                        GraphRoleKind.RecurrenceClear,
                        [destination],
                        Constant: Constant(assignment.Constant)));
            }

            BindChildren(model, definition, source, recurrence.Exceptions, "exceptions", sources);
        }

        if (source.Declaration.DurationSection is { } section)
        {
            // WHY: Names are arbitrary nonempty strings. Preserve the actual declaration relation;
            // parsing the diagnostic source path would merge names with a shared colon prefix.
            var duration = source.Owner!.Declaration.Edge!.Durations.Single(candidate =>
                candidate.Segments.Any(child => ReferenceEquals(child, source.Declaration)));

            AddSelection(
                source,
                GraphRoleKind.DurationEdgeOwner,
                section.EdgeKey,
                duration.Name,
                related: source.Owner);

            AddSelection(source, GraphRoleKind.DurationStart, section.Start);
            AddSelection(source, GraphRoleKind.DurationEnd, section.End);
            AddSelection(source, GraphRoleKind.DurationKind, section.Kind);
            AddSelection(source, GraphRoleKind.DurationBase, section.BaseDuration);
            AddSelection(source, GraphRoleKind.DurationOrigin, section.Origin);
            AddSelection(source, GraphRoleKind.DurationChange, section.ChangeTicks);
            AddSelection(source, GraphRoleKind.DurationElapsed, section.ElapsedTicks);
        }
    }

    /// <summary>Binds node projection, ordering and temporal roles without mixing their rule implementations.</summary>
    private static void BindNode(
        IConventionModel model,
        GraphBoundDefinition definition,
        GraphBoundSource source,
        GraphNodeDeclaration node,
        List<GraphBoundSource> sources
    )
    {
        BindNodeProjections(source, node);
        BindNodeOrder(source, node);

        AddExpression(source, GraphRoleKind.MinimumTransfer, node.MinimumTransfer, typeof(TimeSpan));
        AddExpression(source, GraphRoleKind.MaximumWait, node.MaximumWait, typeof(TimeSpan?));
        BindValidity(model, definition, source, node.Validity, sources);
    }

    /// <summary>Binds validated host projections and their optional applicability predicates.</summary>
    private static void BindNodeProjections(
        GraphBoundSource source,
        GraphNodeDeclaration node
    )
    {
        // WHY: Keep ordered index access to bind declarations in their stored projection and assignment order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var projectionIndex = 0; projectionIndex < node.Projections.Count; projectionIndex++)
        {
            var projection = node.Projections[projectionIndex];

            var navigation = GraphModelValidator.ValidateProjection(source, projection);
            AddExpression(
                source,
                GraphRoleKind.EntityProjection,
                projection.Expression,
                projection.EntityType,
                projection.EntityType.FullName,
                flags: projection.IsOptional
                    ? GraphRoleFlags.Optional
                    : 0);

            var role = source.Roles[^1];
            source.Roles[^1] = role with
            {
                Navigation = navigation,
                Properties = navigation is not null

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    ? Array.AsReadOnly(navigation.ForeignKey.Properties.ToArray())
                    : role.Properties,
            };

            if (projection.AppliesTo is { } appliesTo)
            {
                AddExpression(
                    source,
                    GraphRoleKind.EntityProjection,
                    appliesTo,
                    typeof(bool),
                    projection.EntityType.FullName,
                    flags: GraphRoleFlags.ConditionalProjection);
            }
        }
    }

    /// <summary>Completes the declared node order with its existing key and captures the resulting roles.</summary>
    private static void BindNodeOrder(
        GraphBoundSource source,
        GraphNodeDeclaration node
    )
    {
        // WHY: Keep ordered index access to bind declarations in their stored projection and assignment order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var orderIndex = 0; orderIndex < node.Order.Count; orderIndex++)
        {
            var order = node.Order[orderIndex];

            source.Order.Add(new GraphBoundOrder(BindProperty(source, order.Selection), order.Descending));
        }

        if (source.Key is { } key)
        {
            // WHY: Keep ordered index access to bind declarations in their stored projection and assignment order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var propertyIndex = 0; propertyIndex < key.Properties.Count; propertyIndex++)
            {
                var property = key.Properties[propertyIndex];

                if (!source.Order.Exists(order => order.Property == property))
                {
                    source.Order.Add(new GraphBoundOrder(property, false));
                }
            }
        }

        // WHY: Keep ordered index access to bind declarations in their stored projection and assignment order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var orderIndex = 0; orderIndex < source.Order.Count; orderIndex++)
        {
            var order = source.Order[orderIndex];

            source.Roles.Add(
                new GraphBoundRole(
                    GraphRoleKind.DefaultOrder,
                    [order.Property],
                    Flags: order.Descending
                        ? GraphRoleFlags.Descending
                        : 0));
        }
    }

    /// <summary>Binds structural endpoints before the explicitly declared edge features.</summary>
    private static void BindEdge(
        IConventionModel model,
        GraphBoundDefinition definition,
        GraphBoundSource source,
        GraphEdgeDeclaration edge,
        List<GraphBoundSource> sources
    )
    {
        source.SourceKey = BindEndpoint(definition, source, edge.Source);
        source.TargetKey = BindEndpoint(definition, source, edge.Target);
        source.Key = BindKey(source, edge.Key);

        if (edge.EdgeKind is { } kind)
        {
            source.EdgeKind = BindProperty(source, kind.Selection);
            source.Roles.Add(
                new GraphBoundRole(
                    GraphRoleKind.EdgeKind,
                    [source.EdgeKind],
                    Name: nameof(EdgeKind.Directed),
                    Constant: Constant(kind.Directed)));

            source.Roles.Add(
                new GraphBoundRole(
                    GraphRoleKind.EdgeKind,
                    [source.EdgeKind],
                    Name: nameof(EdgeKind.Undirected),
                    Constant: Constant(kind.Undirected)));
        }

        AddSelection(source, GraphRoleKind.JourneyAvailabilityRule, edge.AvailabilityRule);

        BindEdgeCosts(source, edge);
        BindEdgeDurations(model, definition, source, edge, sources);
        BindValidity(model, definition, source, edge.Validity, sources);
    }

    /// <summary>Binds exact typed cost readers and their explicit write destinations.</summary>
    private static void BindEdgeCosts(
        GraphBoundSource source,
        GraphEdgeDeclaration edge
    )
    {
        foreach (var cost in edge.Costs.OrderBy(item => item.Name, StringComparer.Ordinal))
        {
            GraphModelValidator.ValidateCost(cost);
            var flags = cost.IsSigned
                ? GraphRoleFlags.Signed
                : GraphRoleFlags.None;

            if (cost.Read is { } read)
            {
                AddExpression(
                    source,
                    GraphRoleKind.CostRead,
                    read,
                    cost.CostType,
                    cost.Name,
                    cost.CostType,
                    flags);
            }
            else
            {
                source.Roles.Add(
                    new GraphBoundRole(
                        GraphRoleKind.CostRead,
                        [],
                        cost.Name,
                        ValueType: cost.CostType,
                        Constant: Constant(cost.Constant),
                        Flags: flags));
            }

            AddSelection(source, GraphRoleKind.CostWrite, cost.Write, cost.Name, cost.CostType);
        }
    }

    /// <summary>Binds duration forms and their explicitly owned segment sources.</summary>
    private static void BindEdgeDurations(
        IConventionModel model,
        GraphBoundDefinition definition,
        GraphBoundSource source,
        GraphEdgeDeclaration edge,
        List<GraphBoundSource> sources
    )
    {
        foreach (var duration in edge.Durations.OrderBy(item => item.Name, StringComparer.Ordinal))
        {
            GraphModelValidator.ValidateDuration(duration);
            var flags = duration.RequireFifo
                ? GraphRoleFlags.RequireFifo
                : GraphRoleFlags.None;

            switch (duration.Form)
            {
                case GraphDurationForm.Constant:
                    source.Roles.Add(
                        new GraphBoundRole(
                            GraphRoleKind.DurationConstant,
                            [],
                            duration.Name,
                            ValueType: typeof(TimeSpan),
                            Constant: new GraphConstantValue(
                                typeof(TimeSpan),
                                duration.Constant),
                            Flags: flags));

                    break;
                case GraphDurationForm.Edge:
                    AddExpression(
                        source,
                        GraphRoleKind.DurationRead,
                        duration.Read,
                        typeof(TimeSpan),
                        duration.Name,
                        typeof(TimeSpan),
                        flags);

                    break;
                case GraphDurationForm.Segments:
                    source.Roles.Add(
                        new GraphBoundRole(
                            GraphRoleKind.DurationRead,
                            [],
                            duration.Name,
                            ValueType: typeof(TimeSpan),
                            Flags: flags | GraphRoleFlags.Multiple));

                    BindChildren(
                        model,
                        definition,
                        source,
                        duration.Segments,
                        "duration:" + duration.Name,
                        sources);

                    break;
                default:
                    // WHY: ValidateDuration already requires one complete form before any duration role is bound.
                    throw new InvalidOperationException("A validated duration form has no binding implementation.");
            }

            AddSelection(source, GraphRoleKind.DurationWrite, duration.Write, duration.Name, typeof(TimeSpan));
        }
    }
}
