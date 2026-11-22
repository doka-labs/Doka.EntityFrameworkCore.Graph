namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Selects the actual native row lock; neither choice certifies absent rows or other dependencies.</summary>
internal enum MySqlGraphWriterLock { Share, Update }

/// <summary>
/// Reads current full scalar rows through qualified locking roots and ordinary EF participation filters.
/// </summary>
/// <remarks>
/// Page bounds constrain client-owned rows, not native scans or lock ranges. Native optimizer behavior
/// may lock additional rows from the physical scope before EF participation filters and the outer limit.
/// </remarks>
internal static partial class MySqlGraphWriterSourceQuery
{
    /// <summary>Composes a bounded caller's ordinary snapshot position without introducing current row locks.</summary>
    /// <remarks>The caller retains its original source/header predicates and owns every position snapshot.</remarks>
    internal static IQueryable After(
        IQueryable root,
        MySqlGraphMutationScope frame,
        GraphSourceDescriptor source,
        IReadOnlyList<object?>? position
    )
    {
        if (root.ElementType != source.Metadata.ClrType
            || !ReferenceEquals(source.Metadata.Model, frame.Lease.Context.Model))
        {
            throw Unsupported("An ordinary position requires its actual source type and native model.");
        }

        var locator = MySqlGraphSourceQuery.Locator(source);
        ValidatePhysicalLocator(locator);

        if (position is null)
        {
            return MySqlGraphSourceQuery.Ordered(root, locator);
        }

        var table = new MySqlGraphMutationTable(
            source.Metadata,
            frame.Lease.Context.GetService<ISqlGenerationHelper>());

        var parameters = new List<MySqlGraphParameter>();
        var sql = new StringBuilder(
            MySqlGraphSourceQuery.SqlRootLiteral(
                SelectSql(table, table.Properties)
                    .ToString())).Append(" WHERE ");

        if (MySqlGraphSourceQuery.IntrinsicPresenceSqlRoot(table, "p") is { } presence)
        {
            sql
                .Append('(')
                .Append(presence)
                .Append(") AND ");
        }

        sql.Append(AfterSqlRoot(locator, position, property => table.Column(property, "p"), parameters));
        var addresses = MySqlGraphSourceQuery.SqlRoot(
            frame.Lease.Context,
            source.Metadata,
            sql.ToString(),
            MySqlGraphSourceQuery.NativeParameters(frame.Lease, parameters));

        var outer = Expression.Parameter(root.ElementType, "ordinaryPosition");
        var inner = Expression.Parameter(addresses.ElementType, "ordinaryAddress");
        Expression equal = Expression.Constant(true);

        // WHY: After folds locator operands into the native expression tree in their current order.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var index = 0; index < locator.Count; index++)
        {
            equal = Expression.AndAlso(
                equal,
                MySqlGraphProjection.Equal(
                    MySqlGraphProjection.Property(outer, locator[index]),
                    MySqlGraphProjection.Property(inner, locator[index])));
        }

        // WHY: Both roots use the same ordinary transaction snapshot. A raw address EXISTS
        // adds only seek position; current physical parents cannot replace historical membership.
        var selected = MySqlGraphSourceQuery.Where(
            root,
            Expression.Lambda(
                MySqlGraphSourceQuery.Any(addresses, Expression.Lambda(equal, inner)),
                outer));

        return MySqlGraphSourceQuery.Ordered(selected, locator);
    }

    /// <summary>Binds only an authentic preselected canonical Host-principal purpose.</summary>
    internal static BoundRoot BindCanonicalPrincipal(
        MySqlGraphWriteProtection.CanonicalPrincipalRead purpose,
        IReadOnlyList<IProperty> selected,
        LambdaExpression? participation = null,
        MySqlGraphNativeReadDependency dependency = default,
        MySqlGraphNativeReadDependency.RowInputs? inputs = null,
        IReadOnlyList<(int Input, IProperty Property)>? uses = null
    ) => BoundRoot.CreateCanonicalPrincipal(purpose, selected, participation, dependency, inputs, uses);

    /// <summary>Binds a complete physical or declared logical address without starting native IO.</summary>
    internal static BoundRoot BindAddress(
        MySqlGraphMutationScope frame,
        GraphSourceDescriptor source,
        object graphKey,
        IReadOnlyList<IProperty> nativeProperties,
        IReadOnlyList<object?> modelValues,
        MySqlGraphWriterLock locking
    )
    {
        if (nativeProperties.Count == 0
            || nativeProperties.Count != modelValues.Count)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "A writer address must supply its complete mapped tuple and values.");
        }

        return BoundRoot.Create(frame, source, graphKey, nativeProperties, modelValues, locking);
    }

    /// <summary>Binds a complete address while selecting only required client scalar witnesses.</summary>
    internal static BoundRoot BindAddress(
        MySqlGraphMutationScope frame,
        GraphSourceDescriptor source,
        object graphKey,
        IReadOnlyList<IProperty> nativeProperties,
        IReadOnlyList<object?> modelValues,
        IReadOnlyList<IProperty> selected,
        MySqlGraphWriterLock locking
    )
    {
        ArgumentNullException.ThrowIfNull(selected);

        if (nativeProperties.Count == 0
            || nativeProperties.Count != modelValues.Count)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "A writer address must supply its complete mapped tuple and values.");
        }

        return BoundRoot.Create(
            frame,
            source,
            graphKey,
            nativeProperties,
            modelValues,
            locking,
            selected);
    }

    /// <summary>Borrows the actual operation owner together with a complete current address.</summary>
    internal static BoundRoot BindAddress(
        MySqlGraphWriteProtection owner,
        GraphSourceDescriptor source,
        IReadOnlyList<IProperty> properties,
        IReadOnlyList<object?> values,
        MySqlGraphWriterLock locking,
        IReadOnlyList<IProperty>? selected = null,
        MySqlGraphNativeProtectionRead.Prefix? nativeAddress = null
    )
    {
        if (properties.Count == 0
            || properties.Count != values.Count)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "A writer address must supply its complete mapped tuple and values.");
        }

        return BoundRoot.CreateOwned(
            owner,
            source,
            properties,
            values,
            locking,
            selected,
            nativeAddress);
    }

    /// <summary>Borrows only an actual Host impact range, leaving complete point admission unchanged.</summary>
    internal static BoundRoot BindHostRange(
        MySqlGraphWriteProtection.HostRangeRead purpose
    ) => BoundRoot.CreateHostRange(purpose);

    /// <summary>Borrows the actual operation owner instead of interpreting its frame as a source certificate.</summary>
    internal static BoundRoot BindScope(
        MySqlGraphWriteProtection owner,
        GraphSourceDescriptor source,
        MySqlGraphWriterLock locking
    ) => BoundRoot.CreateOwned(owner, source, [], [], locking);

    /// <summary>Binds bounded current population reads without claiming complete absence protection.</summary>
    internal static BoundRoot BindScope(
        MySqlGraphMutationScope frame,
        GraphSourceDescriptor source,
        object graphKey,
        MySqlGraphWriterLock locking
    ) => BoundRoot.Create(frame, source, graphKey, [], [], locking);

    /// <summary>Reads only selected mapped client scalars while preserving the full EF predicate root.</summary>
    internal static BoundRoot BindScope(
        MySqlGraphMutationScope frame,
        GraphSourceDescriptor source,
        object graphKey,
        IReadOnlyList<IProperty> selected,
        MySqlGraphWriterLock locking
    )
    {
        ArgumentNullException.ThrowIfNull(selected);

        return BoundRoot.Create(
            frame,
            source,
            graphKey,
            [],
            [],
            locking,
            selected);
    }

    /// <summary>Binds only the actual source/domain owned by the sealed native protection capability.</summary>
    internal static BoundRoot BindScope(
        MySqlGraphNativeProofGuard.SourceRead read,
        MySqlGraphWriterLock locking
    ) => BoundRoot.Create(read, [], [], locking);

    /// <summary>Selects narrow client scalars under the same actual protected source capability.</summary>
    internal static BoundRoot BindScope(
        MySqlGraphNativeProofGuard.SourceRead read,
        IReadOnlyList<IProperty> selected,
        MySqlGraphWriterLock locking
    )
    {
        ArgumentNullException.ThrowIfNull(selected);

        return BoundRoot.Create(read, [], [], locking, selected);
    }

    /// <summary>Composes feature participation only under the actual preacquired physical closure.</summary>
    internal static BoundRoot BindFeature(
        MySqlGraphWriteProtection owner,
        GraphSourceDescriptor source,
        IReadOnlyList<IProperty> selected,
        LambdaExpression? participation,
        MySqlGraphFeatureProtection.Protection physical,
        MySqlGraphNativeProofGuard.SourceRead? read,
        MySqlGraphNativeReadDependency dependency = default,
        MySqlGraphNativeReadDependency.RowInputs? inputs = null,
        IReadOnlyList<(int Input, IProperty Property)>? uses = null,
        MySqlGraphNativeProtectionRead.Prefix? nativeAddress = null
    )
    {
        physical.RequireCurrent(owner.Frame, owner.Binding, source, owner.GraphKey);
        read?.ValidateOwner(owner);

        return BoundRoot.CreateFeature(
            owner,
            source,
            selected,
            participation,
            physical,
            read,
            dependency,
            inputs,
            uses,
            nativeAddress);
    }

    /// <summary>Reuses complete ordinary maintenance barriers for structural feature projections.</summary>
    internal static BoundRoot BindMaintenance(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        GraphSourceDescriptor source,
        IReadOnlyList<IProperty> selected,
        LambdaExpression? participation,
        MySqlGraphNativeProofGuard.SourceRead? read,
        MySqlGraphNativeReadDependency dependency = default,
        MySqlGraphNativeReadDependency.RowInputs? inputs = null,
        IReadOnlyList<(int Input, IProperty Property)>? uses = null
    ) => BoundRoot.CreateMaintenance(
        scope,
        source,
        selected,
        participation,
        read,
        dependency,
        inputs,
        uses);

    /// <summary>Binds one complete point under the actual protected source and captured graph operand.</summary>
    internal static BoundRoot BindAddress(
        MySqlGraphNativeProofGuard.SourceRead read,
        IReadOnlyList<IProperty> properties,
        IReadOnlyList<object?> values,
        MySqlGraphWriterLock locking,
        IReadOnlyList<IProperty>? selected = null,
        MySqlGraphNativeProtectionRead.Prefix? nativeAddress = null
    )
    {
        if (properties.Count == 0
            || properties.Count != values.Count)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "A protected source address requires its complete mapped tuple and values.");
        }

        return BoundRoot.Create(read, properties, values, locking, selected, nativeAddress);
    }

    private static bool CompleteAddress(
        GraphSourceDescriptor source,
        IReadOnlyList<IProperty> address,
        IReadOnlyList<IProperty> locator
    )
    {
        if (locator.All(address.Contains))
        {
            return true;
        }

        var declared = AddressProperties(source);

        return declared is { Count: > 0 } && declared.All(address.Contains);
    }

    /// <summary>Returns the same declared complete logical address used by native point qualification.</summary>
    internal static IReadOnlyList<IProperty>? AddressProperties(
        GraphSourceDescriptor source
    )
    {
        var declared = source
                .Key
                ?.Properties
                .Select(property => property.Metadata)
                .ToArray()
            ?? (source.Kind is GraphSourceKind.Instance
                ? source
                    .GraphKey
                    ?.Properties
                    .Select(property => property.Metadata)
                    .ToArray()
                : null);

        if (source.Kind is GraphSourceKind.Edge
            && source.Key is null)
        {
            declared = new[] { source.SourceKey!, source.TargetKey! }
                .SelectMany(key => key.BindingKind is GraphEndpointBindingKind.PrincipalJoin
                    ? key.DependentForeignKey
                    : key.Properties)
                .Select(property => property.Metadata)
                .Concat(
                    source.EdgeKind is { } kind
                        ? [kind.Metadata]
                        : [])
                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();
        }

        return declared;
    }

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    private static GraphQueryException Unsupported(
        string message
    ) => new(GraphQueryFailureReason.UnsupportedCombination, message);
}
