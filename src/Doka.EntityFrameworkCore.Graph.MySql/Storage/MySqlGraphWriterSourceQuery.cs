using System.Collections;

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
internal static class MySqlGraphWriterSourceQuery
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

    /// <summary>Formats actual scalar columns and one qualified table without exporting Host predicates.</summary>
    internal static StringBuilder SelectSql(
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> properties,
        string? delimitedIndex = null,
        bool distinct = false,
        bool forceIndex = true
    ) => SelectSqlCore(
        table,
        properties,
        null,
        null,
        delimitedIndex,
        distinct,
        forceIndex);

    /// <summary>Adds only declared mapped native comparisons to the same scalar projection.</summary>
    internal static StringBuilder SelectSql(
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> properties,
        IReadOnlyList<MySqlGraphNativeProtectionRead.Comparison> comparisons,
        List<MySqlGraphParameter> parameters,
        string? delimitedIndex = null,
        bool distinct = false,
        bool forceIndex = true
    ) => SelectSqlCore(
        table,
        properties,
        comparisons,
        parameters,
        delimitedIndex,
        distinct,
        forceIndex);

    /// <summary>Projects a native match mask and reuses complete PK predicates for bounded reads.</summary>
    internal static (StringBuilder Sql, string Predicate) SelectPointSql(
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> properties,
        IReadOnlyList<MySqlGraphPhysicalSource.PointGroup> groups,
        List<MySqlGraphParameter> parameters,
        string? delimitedIndex = null,
        bool forceIndex = true
    )
    {
        if (groups.Count is < 1 or > 64)
        {
            throw Unsupported("A native point mask requires between one and 64 actual input groups.");
        }

        var locator = table.Metadata.FindPrimaryKey()
                ?.Properties
            ?? throw Unsupported("A native point group requires its complete actual primary key.");

        var predicates = new string[groups.Count];
        var masks = new string[groups.Count];

        for (var group = 0; group < groups.Count; group++)
        {
            var point = groups[group];
            var forward = Address(point.Forward);
            predicates[group] = point.Reverse is null
                ? forward
                : $$"""({{forward}} OR {{Address(point.Reverse)}})""";

            masks[group] = $$"""
                (CASE WHEN {{predicates[group]}} THEN {{
                    (1UL << group).ToString(CultureInfo.InvariantCulture)
                }} ELSE 0 END)
                """;
        }

        // WHY: Aliased inputs can select the same physical row. Native bits preserve every
        // matching input without a CLR key dictionary or one boxed Boolean per group and row.
        var sql = SelectColumnsSql(table, properties, false)
            .Append(", CAST((")
            .AppendJoin(" | ", masks)
            .Append(") AS UNSIGNED) AS __doka_matches");

        AppendProviderColumnsSql(sql, table, properties);

        return (AppendFromSql(sql, table, delimitedIndex, forceIndex), $$"""
            ({{string.Join(" OR ", predicates)}})
            """);

        string Address(
            IReadOnlyList<object?> values
        )
        {
            if (values.Count != locator.Count)
            {
                throw Unsupported("A native point alternative requires every actual primary-key coordinate.");
            }

            var components = new string[locator.Count];

            for (var index = 0; index < components.Length; index++)
            {
                if (values[index] is null)
                {
                    throw Unsupported("A native primary-key point cannot contain a null coordinate.");
                }

                var property = locator[index];
                var name = "point" + parameters.Count.ToString(CultureInfo.InvariantCulture);
                parameters.Add(
                    values[index] switch
                    {
                        MySqlGraphPhysicalSource.PrefixPointInput bound => bound.Parameter(property, name),
                        MySqlGraphPhysicalSource.ProviderOperand observed => observed.Parameter(property, name),
                        _ => new MySqlGraphParameter(
                            name,
                            property.GetRelationalTypeMapping(),
                            MySqlGraphProjection.Snapshot(property, values[index]),
                            false),
                    });

                components[index] = $$"""({{table.Column(property, "p")}} <=> @{{name}})""";
            }

            return $$"""({{string.Join(" AND ", components)}})""";
        }
    }

    private static StringBuilder SelectSqlCore(
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> properties,
        IReadOnlyList<MySqlGraphNativeProtectionRead.Comparison>? comparisons,
        List<MySqlGraphParameter>? parameters,
        string? delimitedIndex,
        bool distinct,
        bool forceIndex
    )
    {
        var sql = SelectColumnsSql(table, properties, distinct);

        if (comparisons is not null)
        {
            ArgumentNullException.ThrowIfNull(parameters);

            // WHY: Append comparisons SQL fragments in their current coordinate order within SelectSqlCore.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < comparisons.Count; index++)
            {
                var comparison = comparisons[index];
                var name = "comparison" + parameters.Count.ToString(CultureInfo.InvariantCulture);
                parameters.Add(
                    new MySqlGraphParameter(
                        name,
                        comparison.ExpectedProperty.GetRelationalTypeMapping(),
                        MySqlGraphProjection.Snapshot(comparison.ExpectedProperty, comparison.Value),
                        comparison.ExpectedProperty.IsNullable));

                sql
                    .Append(", (")
                    .Append(table.Column(comparison.Column, "p"))
                    .Append(" <=> @")
                    .Append(name)
                    .Append(')');
            }

            AppendProviderColumnsSql(sql, table, properties);
        }

        return AppendFromSql(sql, table, delimitedIndex, forceIndex);
    }

    private static StringBuilder SelectColumnsSql(
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> properties,
        bool distinct
    )
    {
        if (properties.Count == 0)
        {
            throw Unsupported("A native scalar page requires its actual mapped projection and complete locator.");
        }

        return new StringBuilder(
                distinct
                    ? "SELECT DISTINCT "
                    : "SELECT ")
            .AppendJoin(
                ", ",
                properties
                    .Select(property => table.Column(property, "p"))
                    .Distinct(StringComparer.Ordinal));
    }

    private static void AppendProviderColumnsSql(
        StringBuilder sql,
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> properties
    )
    {
        var columns = MySqlGraphPhysicalSource.ProviderColumns(table, properties);
        var locator = table.Metadata.FindPrimaryKey()
            ?.Properties;

        for (var index = 0; index < columns.Count; index++)
        {
            var property = columns[index];
            var column = table.Column(property, "p");

            // WHY: Actual tinyint PK values must survive Boolean materialization. Other
            // selected fields retain their own qualified raw carrier and never inherit this cast.
            var numeric = locator?.Contains(property) is true
                && MySqlGraphIdentityFacts.ScalarTypeNameBase(property.GetRelationalTypeMapping()) is "tinyint";

            var raw = numeric
                ? $$"""CAST({{column}} AS SIGNED)"""
                : column;

            sql
                .Append(", ")
                .Append(raw)
                .Append(" AS __doka_raw")
                .Append(index.ToString(CultureInfo.InvariantCulture));
        }
    }

    private static StringBuilder AppendFromSql(
        StringBuilder sql,
        MySqlGraphMutationTable table,
        string? delimitedIndex,
        bool forceIndex = true
    )
    {
        sql
            .Append(" FROM ")
            .Append(table.Address)
            .Append(" AS p");

        sql.Append(IndexHintSql(delimitedIndex, forceIndex));

        return sql;
    }

    /// <summary>Renders only the supplied delimited index under its caller's native hint policy.</summary>
    internal static string IndexHintSql(
        string? delimitedIndex,
        bool forceIndex
    ) => delimitedIndex is null
        ? string.Empty
        : $$"""
        {{
            (forceIndex
                ? " FORCE INDEX ("
                : " USE INDEX (")
        }}{{delimitedIndex}})
        """;

    /// <summary>
    /// Formats one complete native lexicographic position and independent mapped parameter snapshots.
    /// </summary>
    internal static string AfterSql(
        IReadOnlyList<IProperty> properties,
        IReadOnlyList<object?> values,
        Func<IProperty, string> column,
        List<MySqlGraphParameter> parameters
    ) => AfterSqlCore(properties, values, column, parameters, indexed: false);

    /// <summary>Formats the same complete native position with EF-composed indexed argument slots.</summary>
    internal static string AfterSqlRoot(
        IReadOnlyList<IProperty> properties,
        IReadOnlyList<object?> values,
        Func<IProperty, string> column,
        List<MySqlGraphParameter> parameters
    ) => AfterSqlCore(properties, values, column, parameters, indexed: true);

    private static string AfterSqlCore(
        IReadOnlyList<IProperty> properties,
        IReadOnlyList<object?> values,
        Func<IProperty, string> column,
        List<MySqlGraphParameter> parameters,
        bool indexed
    )
    {
        if (properties.Count == 0
            || values.Count != properties.Count)
        {
            throw Unsupported("A native position requires every actual ordered coordinate.");
        }

        var provider = values as MySqlGraphPhysicalSource.ProviderPosition;
        provider?.Require(properties);
        var sql = new StringBuilder("(");
        var names = new string[properties.Count];

        for (var index = 0; index < properties.Count; index++)
        {
            var ordinal = parameters.Count.ToString(CultureInfo.InvariantCulture);
            var name = "after" + ordinal;
            names[index] = indexed
                ? $$"""{{{ordinal}}}"""
                : $$"""@{{name}}""";

            parameters.Add(
                true switch
                {
                    _ when provider is not null => provider.Parameter(index, name),
                    _ when values[index] is MySqlGraphPhysicalSource.ProviderOperand observed => observed.Parameter(
                        properties[index],
                        name),
                    _ => new MySqlGraphParameter(
                        name,
                        properties[index]
                            .GetRelationalTypeMapping(),
                        MySqlGraphProjection.Snapshot(properties[index], values[index]),
                        false),
                });

            if (index != 0)
            {
                sql.Append(" OR ");
            }

            sql.Append('(');

            for (var prefix = 0; prefix < index; prefix++)
            {
                sql
                    .Append(Column(properties[prefix]))
                    .Append(" = ")
                    .Append(names[prefix])
                    .Append(" AND ");
            }

            sql
                .Append(Column(properties[index]))
                .Append(" > ")
                .Append(names[index])
                .Append(')');
        }

        return sql
            .Append(')')
            .ToString();

        string Column(
            IProperty property
        ) => indexed
            ? MySqlGraphSourceQuery.SqlRootLiteral(column(property))
            : column(property);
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
                .ToArray();
        }

        return declared;
    }

    /// <summary>Shares strict eligibility without an actual protected source-read capability.</summary>
    internal static void ValidateShape(
        GraphSourceDescriptor source
    )
    {
        MySqlGraphPhysicalReadBasis.Validate(source.Metadata);
        ValidateRawPhysicalLocator(MySqlGraphSourceQuery.Locator(source));
        var predicates = InspectPredicates(source);

        if (!predicates.IsLocal)
        {
            throw Unsupported("Independent predicate dependencies require their actual coordinated Host protection.");
        }
    }

    /// <summary>Inspects declared coverage without granting a current read or native write permission.</summary>
    internal static GraphSupport InspectShape(
        GraphBinding binding,
        GraphSourceDescriptor source
    ) => InspectShape(binding, source, InspectPredicates(source));

    /// <summary>Inspects the unchanged Host-filter footprint for a separately issued canonical purpose.</summary>
    internal static GraphSupport InspectCanonicalShape(
        GraphBinding binding,
        GraphSourceDescriptor source
    )
    {
        var dependencies = MySqlGraphSourceDependencies.CollectHostSource(source);
        var predicates = new PredicateShape(source.Metadata) { Dependencies = dependencies };

        // WHY: Visit dependencies in captured order while collecting the actual query dependencies.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < dependencies.Count; index++)
        {
            for (var entity = dependencies[index]; entity is not null; entity = entity.BaseType)
            {
                foreach (var filter in entity.GetDeclaredQueryFilters())
                {
                    predicates.Visit(filter.Expression);
                }
            }
        }

        return InspectShape(binding, source, predicates);
    }

    private static GraphSupport InspectShape(
        GraphBinding binding,
        GraphSourceDescriptor source,
        PredicateShape predicates
    )
    {
        binding.Validate();
        MySqlGraphPhysicalReadBasis.Validate(source.Metadata);
        ValidateRawPhysicalLocator(MySqlGraphSourceQuery.Locator(source));

        if (!binding.Descriptor.Sources.Any(candidate => ReferenceEquals(candidate, source)))
        {
            throw Unsupported("Source inquiry requires this actual bound graph definition.");
        }

        if (!predicates.IsStable)
        {
            throw Unsupported("A volatile SQL clock cannot be stabilized by declared Host writer protection.");
        }

        if (!predicates.OperationsQualified)
        {
            throw Unsupported("A source operation has no qualified complete dependency and stability basis.");
        }

        if (predicates.IsLocal)
        {
            return GraphSupport.Supported;
        }

        var proofs = binding
            .Descriptor
            .HostReadProofs
            .Where(proof =>
                proof.SourcePaths.Contains(source.Path, StringComparer.Ordinal)
                || ReferenceEquals(proof.OwnerSource, source))
            .ToArray();

        if (proofs.Length == 0)
        {
            throw Unsupported("The nonlocal source has no exact declared protection owner or source coverage.");
        }

        var entities = predicates.Dependencies;

        // WHY: InspectShape checks entities in stored order and stops at the first invalid coordinate.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var index = 0; index < entities.Count; index++)
        {
            var entity = entities[index];

            if (ReferenceEquals(entity, source.Metadata))
            {
                continue;
            }

            var covered = proofs.Any(proof => ReferenceEquals(proof.OwnerSource?.Metadata, entity)
                || proof.Dependencies.Any(dependency => ReferenceEquals(dependency.Metadata, entity))
                || proof.SourcePaths.Any(path => binding.Descriptor.Sources.Any(candidate =>
                    candidate.Path == path && ReferenceEquals(candidate.Metadata, entity))));

            if (!covered)
            {
                throw Unsupported("A consumed source root is absent from the complete declared protection union.");
            }
        }

        // WHY: Metadata establishes declarations only. The actual guard still owns native
        // ranges, captured B/P, domain identity and sealed before-participation observations.
        return new GraphSupport(
            GraphSupportStatus.Conditional,
            [new GraphSupportRequirement("ActualProtectedSourceReadRequired")]);
    }

    private static PredicateShape InspectPredicates(
        GraphSourceDescriptor source
    )
    {
        var predicates = new PredicateShape(source.Metadata);

        for (var entity = source.Metadata; entity is not null; entity = entity.BaseType)
        {
            foreach (var filter in entity.GetDeclaredQueryFilters())
            {
                predicates.Visit(filter.Expression);
            }
        }

        // WHY: Visit source.Roles in captured order while collecting the actual query dependencies.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < source.Roles.Count; index++)
        {
            var role = source.Roles[index];

            if (role.Kind is GraphRoleKind.SourceFilter)
            {
                predicates.Visit(role.Expression);
            }
        }

        if (!predicates.IsLocal)
        {
            // WHY: A foreign root's unchanged EF filters participate in the same current
            // query. Writer ranges cannot stabilize a clock hidden in one of those filters.
            var dependencies = MySqlGraphSourceDependencies.CollectSource(source);
            predicates.Dependencies = dependencies;

            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < dependencies.Count; index++)
            {
                if (ReferenceEquals(dependencies[index], source.Metadata))
                {
                    continue;
                }

                for (var entity = dependencies[index]; entity is not null; entity = entity.BaseType)
                {
                    foreach (var filter in entity.GetDeclaredQueryFilters())
                    {
                        predicates.Visit(filter.Expression);
                    }
                }
            }
        }

        return predicates;
    }

    /// <summary>Shares actual physical eligibility without certifying predicates or protected absence.</summary>
    internal static void ValidatePhysicalShape(
        IEntityType metadata
    )
    {
        var tables = MySqlGraphIdentityFacts
            .PhysicalTables(metadata)
            .ToArray();

        if (tables.Length != 1
            || metadata.GetViewName() is not null
            || metadata.IsOwned()
            || metadata
                .GetComplexProperties()
                .Any()
            || metadata
                .GetDerivedTypes()
                .Any()
            || metadata.GetMappingStrategy() is "TPT" or "TPC")
        {
            throw Unsupported("This current writer route requires one flat or selected leaf TPH physical source.");
        }

        var table = tables[0];

        if (metadata
            .Model
            .GetEntityTypes()
            .Any(other => other.GetRootType() != metadata.GetRootType()
                && StoreObjectIdentifier.Create(other, StoreObjectType.Table) == table))
        {
            throw Unsupported("A shared physical table requires its separately qualified writer read basis.");
        }
    }

    /// <summary>Checks existing locator roundtrip facts independently of any participation predicate.</summary>
    internal static void ValidatePhysicalLocator(
        IReadOnlyList<IProperty> locator
    )
    {
        // WHY: ValidatePhysicalLocator checks locator in stored order and stops at the first invalid coordinate.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var index = 0; index < locator.Count; index++)
        {
            var property = locator[index];

            if (property.IsNullable
                || !MySqlGraphIdentityFacts.PhysicalSeekMapping(property.GetRelationalTypeMapping()))
            {
                throw Unsupported("The physical writer cursor has no qualified lossless native roundtrip.");
            }
        }
    }

    /// <summary>Checks the closed native store profile before the actual reader qualifies its wire carrier.</summary>
    internal static void ValidateRawPhysicalLocator(
        IReadOnlyList<IProperty> locator
    )
    {
        // WHY: ValidateRawPhysicalLocator checks locator in stored order and stops at the first invalid coordinate.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var index = 0; index < locator.Count; index++)
        {
            var property = locator[index];

            // WHY: Current pages keep provider scalars before Host decoding. The separate ordinary
            // model-position route still requires its existing decoded roundtrip profile.
            if (property.IsNullable
                || !MySqlGraphIdentityFacts.PhysicalSeekStoreType(property.GetRelationalTypeMapping()))
            {
                throw Unsupported("The current native cursor has no qualified nonnullable closed store key.");
            }
        }
    }

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    private static GraphQueryException Unsupported(
        string message
    ) => new(GraphQueryFailureReason.UnsupportedCombination, message);

    /// <summary>Owns query/position state and scalar batches while borrowing the existing frame.</summary>
    internal sealed class BoundRoot : IDisposable
    {
        private readonly IProperty[] _address;
        private readonly MySqlGraphWriteProtection.CanonicalPrincipalRead? _canonical;
        private readonly GraphModelDescriptor _definition;
        private readonly MySqlGraphNativeReadDependency _dependency;
        private readonly IEntityType[] _entities;
        private readonly MySqlGraphFeatureProtection.Protection? _features;
        private readonly MySqlGraphMutationScope _frame;
        private readonly object _graphKey;
        private readonly MySqlGraphWriteProtection.HostRangeRead? _hostRange;
        private readonly (int Input, IProperty Property)[]? _inputUses;
        private readonly MySqlGraphNativeReadDependency.RowInputs? _inputs;
        private readonly IReadOnlyList<IProperty> _locator;
        private readonly MySqlGraphWriterLock _locking;
        private readonly MySqlGraphWriteProtection? _owner;
        private readonly LambdaExpression? _participation;
        private readonly IProperty[] _physicalProperties;
        private readonly IProperty[] _properties;
        private readonly IProperty[] _rawProperties;
        private readonly GraphSourceDescriptor _source;
        private readonly MySqlGraphNativeProofGuard.SourceRead? _sourceRead;
        private readonly MySqlGraphMutationTable _table;
        private readonly object?[] _values;
        private NativePosition? _after;
        private bool _disposed;
        private bool _ended;
        private MySqlGraphOrdinarySourceRead.Page? _nativePage;
        private MySqlGraphRows<object?[]>? _pageRows;
        private MySqlGraphNativeProtectionRead.Prefix? _pointPrefix;
        private bool _positionReserved;
        private bool _scopeAddressPrepared;
        private MySqlGraphNativeProtectionRead.Prefix? _scopePrefix;
        private MySqlGraphNativeColumnFacts.ProtectedColumns? _sourceColumns;
        private MySqlGraphNativeLocator? _sourceLocator;

        private BoundRoot(
            MySqlGraphMutationScope frame,
            GraphSourceDescriptor source,
            object graphKey,
            IReadOnlyList<IProperty> address,
            IReadOnlyList<object?> values,
            MySqlGraphWriterLock locking,
            IReadOnlyList<IProperty>? selected = null,
            MySqlGraphNativeProofGuard.SourceRead? sourceRead = null,
            MySqlGraphFeatureProtection.Protection? features = null,
            MySqlGraphWriteProtection? owner = null,
            LambdaExpression? participation = null,
            MySqlGraphNativeProtectionRead.Prefix? nativeAddress = null,
            MySqlGraphNativeReadDependency dependency = default,
            MySqlGraphWriteProtection.CanonicalPrincipalRead? canonical = null,
            MySqlGraphNativeReadDependency.RowInputs? inputs = null,
            IReadOnlyList<(int Input, IProperty Property)>? uses = null,
            MySqlGraphWriteProtection.HostRangeRead? hostRange = null
        )
        {
            if (locking is not (MySqlGraphWriterLock.Share or MySqlGraphWriterLock.Update))
            {
                throw new ArgumentOutOfRangeException(nameof(locking));
            }

            if (canonical is not null)
            {
                canonical.ValidateCurrent(frame, source);
                _ = InspectCanonicalShape(canonical.Binding, source);
            }
            else if (owner?.Initialization is { } initialization)
            {
                initialization.RequireCurrent(frame, owner.Binding);
                _ = InspectShape(owner.Binding, source);
            }
            else if (sourceRead is null)
            {
                ValidateShape(source);
            }
            else
            {
                _ = InspectShape(sourceRead.Binding, source);
                sourceRead.ValidateCurrent(frame, source);
            }

            frame.Validate(frame.Execution.CancellationToken);
            hostRange?.ValidateCurrent(frame, source);

            if (!ReferenceEquals(source.Metadata.Model, frame.Lease.Context.Model))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.InvalidRequest,
                    "The writer source belongs to a different actual host model.");
            }

            if (source.GraphKey is { } graph
                && !graph.CanonicalType.IsInstanceOfType(graphKey))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.InvalidRequest,
                    "The writer scope does not match its complete declared canonical key type.");
            }

            _frame = frame;
            _sourceRead = sourceRead;
            _features = features;
            _owner = owner ?? sourceRead?.Owner;
            _canonical = canonical;
            _hostRange = hostRange;
            _participation = participation;
            _owner?.ValidateSourceOperand(frame);

            if (sourceRead is not null
                && _owner is not null)
            {
                sourceRead.ValidateOwner(_owner);
            }

            if (participation is not null
                && (participation.ReturnType != typeof(bool)
                    || participation.Parameters.Count != 1
                    || participation.Parameters[0].Type != source.Metadata.ClrType))
            {
                throw Unsupported("Feature participation requires its exact mapped row and Boolean expression.");
            }

            if (features is not null)
            {
                var actual = owner ?? throw Unsupported("A feature root requires its actual maintenance owner.");
                features.RequireCurrent(frame, actual.Binding, source, graphKey);

                if (GraphSourceScope.IsAuxiliary(source.Kind)
                    && participation is null)
                {
                    throw Unsupported("An auxiliary feature root requires complete declared owner participation.");
                }
            }

            _source = source;
            _graphKey = graphKey;
            _table = new MySqlGraphMutationTable(
                source.Metadata,
                frame.Lease.Context.GetService<ISqlGenerationHelper>());

            nativeAddress?.RequireCurrent(frame, _table);
            _pointPrefix = nativeAddress;
            _scopePrefix = _owner?.TryRequireSourceScope(source);
            _physicalProperties = _table.Properties;
            _entities = [source.Metadata];
            _locator = MySqlGraphSourceQuery.Locator(source);

            if (selected is null)
            {
                _properties = _physicalProperties;
            }
            else
            {
                if (selected.Any(property => !_physicalProperties.Contains(property)))
                {
                    throw Unsupported("A narrow writer projection requires actual mapped properties of its source.");
                }

                // WHY: EF still sees the complete physical root for its unchanged filters. Only
                // the outer client projection is narrow; the full locator remains available for seek.
                _properties = selected
                    .Concat(_locator)
                    .Distinct()
                    .ToArray();
            }

            Properties = Array.AsReadOnly(_properties);
            _definition = _owner?.Binding.Descriptor ?? sourceRead?.Binding.Descriptor ?? frame.Binding.Descriptor;
            dependency.RequireCurrent(frame, _definition);
            _dependency = dependency;

            if (inputs is null != uses is null)
            {
                throw Unsupported("Current input predicates require both the actual row and its declared uses.");
            }

            if (inputs is not null
                && uses is not null)
            {
                inputs.RequireCurrent(frame, _definition);
                _inputs = inputs;
                _inputUses = uses.ToArray();

                // WHY: Validate each frozen input-use ordinal and mapped property before native query composition can
                // consume it.
                // ReSharper disable once LoopCanBeConvertedToQuery
                foreach (var use in _inputUses)
                {
                    if (use.Input < 0
                        || use.Input >= inputs.Count
                        || !_physicalProperties.Contains(use.Property))
                    {
                        throw Unsupported(
                            "A current input use must name its actual row operand and mapped source column.");
                    }
                }
            }

            // WHY: Model payloads remain typed EF projections. Only the actual finite native
            // locator/proof-origin fields have query-only carriers and become raw page operands.
            var direct = source.Kind is GraphSourceKind.Edge
                && MySqlGraphMutationGroup.Find(frame.Binding) is { CaptureDirect: true } group
                && ReferenceEquals(group.Scope.Binding.Descriptor, _definition);

            _rawProperties = (direct
                    ? GraphWorksetDescriptor.NativeReadFields(_definition, source)
                    : GraphWorksetDescriptor.AddressFields(_definition, source))
                .Where(field => _properties.Contains(field.Origin))
                .Select(field => field.Origin)
                .Distinct()
                .ToArray();

            _address = address.ToArray();
            _values = new object?[values.Count];
            _locking = locking;

            for (var index = 0; index < address.Count; index++)
            {
                if (!_physicalProperties.Contains(address[index]))
                {
                    throw Unsupported("A writer address is not a scalar property of its actual physical source.");
                }

                if (values[index] is null
                    && !address[index].IsNullable)
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.InvalidRequest,
                        "A required writer address coordinate cannot be null.");
                }

                _values[index] = address[index]
                    .GetKeyValueComparer()
                    .Snapshot(values[index]);
            }

            var complete = _scopePrefix is not null && source.GraphKey is { } scope
                ? address
                    .Concat(scope.Properties.Select(property => property.Metadata))
                    .Distinct()
                    .ToArray()
                : address;

            if (hostRange is null
                && address.Count != 0
                && !CompleteAddress(source, complete, _locator))
            {
                throw Unsupported("A writer point root requires its complete physical or declared logical identity.");
            }
        }

        /// <summary>Gets mapped scalar columns preceding a returned page array's operational ordinal.</summary>
        internal IReadOnlyList<IProperty> Properties { get; }

        /// <summary>Borrows the published origin relation and its complete recursive lifetime.</summary>
        internal MySqlGraphNativeReadDependency Dependency
        {
            get
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _dependency.RequireCurrent(_frame, _definition);

                return _dependency;
            }
        }

        /// <summary>Borrows the one post-MDL witness acquired for this root's exact finite source columns.</summary>
        internal MySqlGraphNativeColumnFacts.ProtectedColumns? SourceColumns
        {
            get
            {
                ObjectDisposedException.ThrowIf(_disposed, this);

                if (_owner is { } owner)
                {
                    return owner.RequireSourceColumns(_source);
                }

                var binding = _sourceRead?.Binding ?? _frame.Binding;
                var selected = MySqlGraphPhysicalReadBasis.RequiredColumns(binding, _source);

                if (selected.Count == 0)
                {
                    return null;
                }

                var locator = _sourceLocator
                    ?? throw Invariant("Prepare this source's complete locator before borrowing its native columns.");

                locator.RequireCurrent(_frame, _source.Metadata);
                var columns = _sourceColumns
                    ?? throw Invariant("Prepare this source's native columns before composing its query.");

                columns.RequireCurrent(_frame);

                foreach (var property in selected)
                {
                    _ = columns.RequireSource(_frame, _definition, _source, property);
                }

                return columns;
            }
        }

        /// <summary>Releases the retained cursor without changing Host locks or transaction ownership.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _sourceLocator = null;
            _scopePrefix = null;
            _pointPrefix = null;
            _scopeAddressPrepared = false;
            var failure = ReleaseReadPage();
            var sourceColumns = _sourceColumns;
            _sourceColumns = null;
            failure = CaptureCleanup(sourceColumns, failure);

            try
            {
                ReleasePosition();
            }
            catch (Exception cleanup)
            {
                failure = MySqlGraphMutationCleanup.Append(_frame.Boundary, failure, cleanup);
            }

            Array.Clear(_values);
            GraphReadCleanup.Throw(failure);
        }

        /// <summary>Creates a validated borrower of the existing logical frame and physical source.</summary>
        internal static BoundRoot Create(
            MySqlGraphMutationScope frame,
            GraphSourceDescriptor source,
            object graphKey,
            IReadOnlyList<IProperty> address,
            IReadOnlyList<object?> values,
            MySqlGraphWriterLock locking,
            IReadOnlyList<IProperty>? selected = null
        ) => new(
            frame,
            source,
            graphKey,
            address,
            values,
            locking,
            selected);

        /// <summary>Retains only the actual operation owner selected before its source acquisition.</summary>
        internal static BoundRoot CreateOwned(
            MySqlGraphWriteProtection owner,
            GraphSourceDescriptor source,
            IReadOnlyList<IProperty> address,
            IReadOnlyList<object?> values,
            MySqlGraphWriterLock locking,
            IReadOnlyList<IProperty>? selected = null,
            MySqlGraphNativeProtectionRead.Prefix? nativeAddress = null
        )
        {
            owner.ValidateSourceOperand(owner.Frame);

            return new BoundRoot(
                owner.Frame,
                source,
                owner.GraphKey,
                address,
                values,
                locking,
                selected,
                owner: owner,
                nativeAddress: nativeAddress);
        }

        /// <summary>Derives a range only from the actual qualified Host purpose and its native operand.</summary>
        internal static BoundRoot CreateHostRange(
            MySqlGraphWriteProtection.HostRangeRead purpose
        )
        {
            var owner = purpose.Owner;
            purpose.ValidateCurrent(owner.Frame, purpose.Source);

            return new BoundRoot(
                owner.Frame,
                purpose.Source,
                owner.GraphKey,
                purpose.Properties,
                purpose.Values,
                MySqlGraphWriterLock.Share,
                sourceRead: purpose.Read,
                owner: owner,
                nativeAddress: purpose.NativeAddress,
                hostRange: purpose);
        }

        internal static BoundRoot CreateCanonicalPrincipal(
            MySqlGraphWriteProtection.CanonicalPrincipalRead purpose,
            IReadOnlyList<IProperty> selected,
            LambdaExpression? participation,
            MySqlGraphNativeReadDependency dependency,
            MySqlGraphNativeReadDependency.RowInputs? inputs = null,
            IReadOnlyList<(int Input, IProperty Property)>? uses = null
        )
        {
            purpose.ValidateOwner(purpose.Owner);

            return new BoundRoot(
                purpose.Frame,
                purpose.Source,
                purpose.GraphOperand,
                [],
                [],
                MySqlGraphWriterLock.Share,
                selected,
                owner: purpose.Owner,
                participation: participation,
                dependency: dependency,
                canonical: purpose,
                inputs: inputs,
                uses: uses);
        }

        /// <summary>
        /// Derives frame, source and the one borrowed operand only from the actual source capability.
        /// </summary>
        internal static BoundRoot Create(
            MySqlGraphNativeProofGuard.SourceRead read,
            IReadOnlyList<IProperty> address,
            IReadOnlyList<object?> values,
            MySqlGraphWriterLock locking,
            IReadOnlyList<IProperty>? selected = null,
            MySqlGraphNativeProtectionRead.Prefix? nativeAddress = null
        )
        {
            ArgumentNullException.ThrowIfNull(read);
            read.ValidateCurrent(read.Frame, read.Source);

            return new BoundRoot(
                read.Frame,
                read.Source,
                read.GraphOperand,
                address,
                values,
                locking,
                selected,
                read,
                nativeAddress: nativeAddress);
        }

        /// <summary>Derives feature scope and native closure only from the original maintenance owner.</summary>
        internal static BoundRoot CreateFeature(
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
        ) => new(
            owner.Frame,
            source,
            owner.GraphKey,
            [],
            [],
            MySqlGraphWriterLock.Share,
            selected,
            read,
            physical,
            owner: owner,
            participation: participation,
            dependency: dependency,
            inputs: inputs,
            uses: uses,
            nativeAddress: nativeAddress);

        /// <summary>Reuses actual complete structural maintenance barriers and selected source admission.</summary>
        internal static BoundRoot CreateMaintenance(
            MySqlGraphWriteProtection.MaintenanceScope scope,
            GraphSourceDescriptor source,
            IReadOnlyList<IProperty> selected,
            LambdaExpression? participation,
            MySqlGraphNativeProofGuard.SourceRead? read,
            MySqlGraphNativeReadDependency dependency = default,
            MySqlGraphNativeReadDependency.RowInputs? inputs = null,
            IReadOnlyList<(int Input, IProperty Property)>? uses = null
        )
        {
            var owner = scope.Protection;

            if (GraphSourceScope.IsAuxiliary(source.Kind))
            {
                throw Unsupported("An auxiliary source requires its complete physical owner closure.");
            }

            read?.ValidateOwner(owner);

            return new BoundRoot(
                owner.Frame,
                source,
                owner.GraphKey,
                [],
                [],
                MySqlGraphWriterLock.Share,
                selected,
                read,
                owner: owner,
                participation: participation,
                dependency: dependency,
                inputs: inputs,
                uses: uses);
        }

        /// <summary>
        /// Validates the original live frame/source and borrowed operation operand before dependent use.
        /// </summary>
        /// <remarks>This checks internal provenance, not public key equality or arbitrary array authenticity.</remarks>
        internal void ValidateOwner(
            MySqlGraphMutationScope frame,
            GraphSourceDescriptor source,
            object graphOperand,
            MySqlGraphWriteProtection? owner = null
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!ReferenceEquals(_frame, frame)
                || !ReferenceEquals(_source, source)
                || !ReferenceEquals(_graphKey, graphOperand))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.InvalidRequest,
                    "The writer root does not belong to this actual frame, source and borrowed scope operand.");
            }

            if (_sourceRead is not null)
            {
                _sourceRead.ValidateOwner(
                    owner
                    ?? throw new GraphQueryException(
                        GraphQueryFailureReason.InvalidRequest,
                        "A protected source root requires its actual operation owner."));
            }

            if (_canonical is { } canonical)
            {
                canonical.ValidateOwner(
                    owner
                    ?? throw Invariant("The canonical principal root requires its original operation owner."));
            }

            _frame.Validate(_frame.Execution.CancellationToken);
        }

        /// <summary>Requires the exact canonical purpose used by this private native-root constructor.</summary>
        internal void RequireCanonicalPurpose(
            MySqlGraphWriteProtection.CanonicalPrincipalRead purpose
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!ReferenceEquals(_canonical, purpose))
            {
                throw Invariant("The native root was not constructed for this actual canonical principal purpose.");
            }

            purpose.ValidateOwner(_owner ?? throw Invariant("The canonical root has no actual native owner."));
        }

        /// <summary>Reads one mapped value without materializing or retaining the corresponding host entity.</summary>
        internal object? Value(
            object?[] row,
            IProperty property
        )
        {
            var index = Array.IndexOf(_properties, property);

            if (index < 0
                || (row.Length != _properties.Length
                    && (row.Length != _properties.Length + 1 || row[^1] is not int)))
            {
                throw new ArgumentException("The scalar row or property does not belong to this writer root.");
            }

            return row[index];
        }

        /// <summary>Reconstructs direct coordinates using the existing component facts, including literals.</summary>
        internal object?[] Components(
            GraphKeyDescriptor key,
            object?[] row
        )
        {
            if (key.BindingKind is not GraphEndpointBindingKind.Direct)
            {
                throw Unsupported("Joined canonical endpoints require their separately protected principal row.");
            }

            var values = new object?[key.Components.Count];

            for (var index = 0; index < values.Length; index++)
            {
                var component = key.Components[index];
                values[index] = component.Property is { } property
                    ? Value(row, property.Metadata)
                    : component.Literal!.Value;
            }

            return values;
        }

        /// <summary>Reads direct model values and finite raw origins from the same genuine native row owner.</summary>
        /// <remarks>The final cell is the actual native row ordinal, outside the mapped property list.</remarks>
        internal async ValueTask<MySqlGraphRows<object?[]>?> ReadAsync(
            GraphExecutionScope execution,
            int maximum,
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum);

            if (!execution.SharesExecution(_frame.Execution))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.InvalidRequest,
                    "The writer root belongs to a different logical execution.");
            }

            MySqlGraphRows<object?[]>? batch = null;
            MySqlGraphDirectQuery? direct = null;
            MySqlGraphOrdinarySourceRead.Page? native = null;
            MySqlGraphMutationScope.NativeObservation? processing = null;

            try
            {
                GraphReadCleanup.Throw(ReleaseReadPage());
                _frame.Validate(cancellationToken);
                _sourceRead?.ValidateCurrent(_frame, _source);
                _canonical?.ValidateCurrent(_frame, _source);
                _hostRange?.ValidateCurrent(_frame, _source);
                _dependency.RequireCurrent(_frame, _definition);

                if (_ended)
                {
                    return null;
                }

                var facts = await _frame
                    .GetRuntimeFactsAsync(cancellationToken)
                    .ConfigureAwait(false);

                await facts
                    .EnsureTransactionalAsync(
                        _frame.Lease,
                        execution,
                        _entities,
                        cancellationToken)
                    .ConfigureAwait(false);

                await EnsureLocatorAsync(cancellationToken)
                    .ConfigureAwait(false);

                var readMaximum = maximum;

                if (!_positionReserved)
                {
                    if (execution.RemainingRetainedRecords is < 3)
                    {
                        // WHY: An empty native proof needs no fabricated cursor. A nonempty
                        // page still uses exactly cursor + joint container + one logical row.
                        readMaximum = 0;
                    }
                    else
                    {
                        execution.Retain(1);
                        _positionReserved = true;
                    }
                }

                // WHY: Model slots keep their original provider reader semantics. Only the
                // separate finite raw-origin slots use fixed CAST/CONCAT wire representations.
                direct = MySqlGraphDirectQuery.CreateJointCurrent(
                    CurrentView.ForCursor(this),
                    _properties,
                    _rawProperties,
                    readMaximum);

                native = await MySqlGraphOrdinarySourceRead
                    .OpenAsync(direct, cancellationToken)
                    .ConfigureAwait(false);

                var prepared = direct;
                direct = null;
                GraphReadCleanup.Throw(CaptureCleanup(prepared, null));
                _frame.Validate(cancellationToken);

                _canonical?.ValidateCurrent(_frame, _source);
                _hostRange?.ValidateCurrent(_frame, _source);

                if (native is null)
                {
                    _ended = true;
                    ReleasePosition();

                    return null;
                }

                processing = _frame.BeginNativeScalarObservation(cancellationToken);
                native.RequireCurrent(_frame, _source);
                batch = native.TakeModelRows();

                if (batch.Count == 0
                    || batch.Count != native.Count
                    || !_positionReserved)
                {
                    throw Invariant("The joint native source page has no actual bounded model row or cursor.");
                }

                for (var index = 0; index < batch.Count; index++)
                {
                    var actual = batch[index];

                    if (actual.Length != _properties.Length + 1
                        || actual[^1] is not int sequence
                        || sequence != index)
                    {
                        throw Invariant("The joint model view changed its actual native row ordinal.");
                    }
                }

                _after ??= NativePosition.Capture(_frame, _source, _locator, native);
                _after.MoveAfter(native);
                _dependency.RequireCurrent(_frame, _definition);
                _canonical?.ValidateCurrent(_frame, _source);
                _hostRange?.ValidateCurrent(_frame, _source);
                _nativePage = native;
                _pageRows = batch;
                native = null;
                processing.Value.Dispose();
                processing = null;

                return batch;
            }
            catch (Exception primary)
            {
                var failure = CaptureCleanup(direct, primary);
                failure = CaptureCleanup(batch, failure);
                failure = CaptureCleanup(native, failure);
                failure = ReleaseReadPage(failure);
                _ended = true;

                try
                {
                    ReleasePosition();
                }
                catch (Exception cleanup)
                {
                    failure = MySqlGraphMutationCleanup.Append(_frame.Boundary, failure, cleanup);
                }

                processing?.Dispose();
                GraphReadCleanup.Throw(failure);

                throw;
            }
        }

        private async ValueTask EnsureLocatorAsync(
            CancellationToken cancellationToken
        )
        {
            if (_owner is not null)
            {
                await _owner
                    .EnsureSourceLocatorAsync(_source, cancellationToken)
                    .ConfigureAwait(false);

                await _owner
                    .EnsureSourceReadBasisAsync(_source, cancellationToken)
                    .ConfigureAwait(false);

                _sourceLocator = _owner.RequireSourceLocator(_source);
                _scopePrefix ??= _owner.TryRequireSourceScope(_source);
            }

            if (_pointPrefix is null
                && ((_scopePrefix is null
                        && (_address.Length != 0 || _source.GraphKey?.Properties.Count > 0))
                    || (_sourceLocator is null && !_frame.Boundary.HasQualifiedRollbackMarker)))
            {
                var (values, comparisons) = NativePoint();
                var acquired = await MySqlGraphWriteProtection
                    .AcquireCurrentLocatorAsync(
                        _frame,
                        _table,
                        values,
                        _locking,
                        comparisons,
                        cancellationToken)
                    .ConfigureAwait(false);

                _sourceLocator = acquired.Locator;
                _pointPrefix = acquired.Prefix;
            }
            else if (_sourceLocator is null)
            {
                if (_pointPrefix is not null)
                {
                    throw Invariant("The native source address lost its matching locator acquisition.");
                }

                _sourceLocator = await MySqlGraphWriteProtection
                    .AcquireMetadataLocatorAsync(
                        _frame,
                        _table,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            _scopePrefix?.RequireCurrent(_frame, _table);
            _pointPrefix?.RequireCurrent(_frame, _table);

            if (_scopePrefix is not null
                && _pointPrefix is null
                && _address.Length != 0
                && !_scopeAddressPrepared)
            {
                // WHY: The completed owner scope protects the entire range. Its narrower current
                // predicate still needs every address role. Reuse the owned operand array so preparation
                // retains neither a second tuple nor per-coordinate containers.
                using var binding = _frame.Lease.Connection.DbConnection.CreateCommand();

                for (var index = 0; index < _address.Length; index++)
                {
                    var property = _address[index];
                    object? input = null;

                    if (_values[index] is { } value)
                    {
                        var parameter = new MySqlGraphParameter(
                            "address" + index.ToString(CultureInfo.InvariantCulture),
                            property.GetRelationalTypeMapping(),
                            value,
                            property.IsNullable);

                        var native = MySqlGraphCommand.BindNativeParameter(binding, parameter) as MySqlParameter
                            ?? throw Invariant("A scoped address requires its actual prepared native input.");

                        input = MySqlGraphNativeParameter
                            .CaptureNative(native)
                            .RetainInputValue();
                    }

                    _values[index] = input;
                }

                _scopeAddressPrepared = true;
            }

            var locator = _sourceLocator
                ?? throw Invariant("The current source has no actual complete-primary certificate.");

            locator.RequireCurrent(_frame, _table);

            if (_owner is null
                && _sourceColumns is null)
            {
                var binding = _owner?.Binding ?? _sourceRead?.Binding ?? _frame.Binding;
                _sourceColumns = await MySqlGraphPhysicalReadBasis
                    .ReadSourceColumnsAsync(
                        _frame,
                        binding,
                        _source,
                        locator,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            RequireSourceBasis();
        }

        private void RequireSourceBasis() => _ = SourceColumns;

        private (Dictionary<IProperty, object?> Values,
            IReadOnlyList<MySqlGraphNativeProtectionRead.Comparison> Comparisons) NativePoint()
        {
            var values = _scopePrefix is { } scoped
                ? new Dictionary<IProperty, object?>(scoped.BindValues(_frame, _table))
                : new Dictionary<IProperty, object?>();

            var comparisons = new List<MySqlGraphNativeProtectionRead.Comparison>();

            if (_scopePrefix is null
                && _source.GraphKey is { } graph)
            {
                var parts = MySqlGraphProjection.Split(graph, _graphKey);

                // WHY: Bind physical graph components in canonical component order before creating the native point
                // range.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < graph.Components.Count; index++)
                {
                    var component = graph.Components[index];

                    if (component.Property is { } property)
                    {
                        Add(property.Metadata, parts[component.Index]);
                    }
                }
            }

            for (var index = 0; index < _address.Length; index++)
            {
                Add(_address[index], _values[index]);
            }

            return (values, comparisons);

            void Add(
                IProperty property,
                object? value
            )
            {
                if (!values.TryAdd(property, value))
                {
                    // WHY: The actual column, including its collation, compares repeated graph
                    // and address roles. The first real point remains scoped; logical SQL keeps both ANDs.
                    comparisons.Add(new MySqlGraphNativeProtectionRead.Comparison(property, property, value));
                }
            }
        }

        /// <summary>Borrows the genuine native owner without transferring its current model page.</summary>
        internal MySqlGraphOrdinarySourceRead.Page BorrowNativePage(
            MySqlGraphRows<object?[]> rows
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!ReferenceEquals(rows, _pageRows))
            {
                throw Invariant("The model view does not belong to this actual native source page.");
            }

            var native = _nativePage ?? throw Invariant("The actual native source page is absent.");
            native.RequireCurrent(_frame, _source);

            return native;
        }

        /// <summary>Transfers only the genuine native owner behind this exact returned joint model view.</summary>
        internal MySqlGraphOrdinarySourceRead.Page TakeNativePage(
            MySqlGraphRows<object?[]> rows
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!ReferenceEquals(rows, _pageRows))
            {
                throw Invariant("The model view does not belong to this actual native source page.");
            }

            var native = _nativePage ?? throw Invariant("The actual native source page is absent.");
            native.RequireCurrent(_frame, _source);
            _nativePage = null;
            _pageRows = null;

            return native;
        }

        /// <summary>Releases the untransferred joint owner, preserving an earlier failure.</summary>
        internal Exception? ReleaseReadPage(
            Exception? failure = null
        )
        {
            var native = _nativePage;
            _nativePage = null;
            _pageRows = null;

            return CaptureCleanup(native, failure);
        }

        private Exception? CaptureCleanup(
            IDisposable? owner,
            Exception? failure
        )
        {
            var cleanup = GraphReadCleanup.Capture(owner, null);

            return cleanup is null
                ? failure
                : MySqlGraphMutationCleanup.Append(_frame.Boundary, failure, cleanup);
        }

        /// <summary>Composes the complete actual current locking scope for bounded native membership queries.</summary>
        /// <remarks>The caller owns bounded projections; this root never materializes Host entities.</remarks>
        internal IQueryable CurrentQuery() => BuildCurrentQuery(includePosition: false);

        /// <summary>Prepares the actual native address/column authority before a bounded composed projection.</summary>
        internal async ValueTask<IQueryable> PrepareCurrentQueryAsync(
            CancellationToken cancellationToken
        )
        {
            await EnsureLocatorAsync(cancellationToken)
                .ConfigureAwait(false);

            return CurrentQuery();
        }

        /// <summary>Borrows complete physical-key SQL from this same genuinely scoped current read.</summary>
        internal string CurrentLocatorSql(
            MySqlGraphSession session,
            GraphSourceDescriptor source,
            IReadOnlyList<IProperty> locator,
            List<MySqlGraphParameter> parameters
        )
        {
            RequireQueryEnvelope();

            if (!ReferenceEquals(session.MutationOwner, _frame)
                || !ReferenceEquals(source, _source)
                || !_locator.SequenceEqual(locator))
            {
                throw Invariant("A current physical-key cursor lost its actual source, scope or complete locator.");
            }

            return Sql(parameters, includePosition: false, nativeProperties: _locator, indexed: false);
        }

        internal bool IsSource(
            GraphSourceDescriptor source
        ) => ReferenceEquals(_source, source);

        private void RequireQueryEnvelope()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _owner?.ValidateSourceOperand(_frame);
            _sourceRead?.ValidateCurrent(_frame, _source);
            _canonical?.ValidateCurrent(_frame, _source);
            _hostRange?.ValidateCurrent(_frame, _source);
            _dependency.RequireCurrent(_frame, _definition);
            _features?.RequireCurrent(_frame, _owner!.Binding, _source, _graphKey);
            _inputs?.RequireCurrent(_frame, _definition);
            RequireSourceBasis();
            _frame.Validate(_frame.Execution.CancellationToken);
        }

        private IQueryable BuildCurrentQuery(
            bool includePosition
        )
        {
            RequireQueryEnvelope();
            var parameters = new List<MySqlGraphParameter>();
            var sql = Sql(parameters, includePosition);
            var native = MySqlGraphSourceQuery.SqlRoot(
                _frame.Lease.Context,
                _source.Metadata,
                sql,
                MySqlGraphSourceQuery.NativeParameters(_frame.Lease, parameters));

            // WHY: Mapped scope/address operands belong to their original native acquisition.
            // Reapplying the model GraphKey would invoke its Host converter again on each page.
            var current = MySqlGraphSourceQuery.LiteralScope(native, _source, _graphKey);

            if (_canonical is null)
            {
                current = MySqlGraphSourceQuery.SourceFilters(current, _source);
            }

            if (_participation is not null)
            {
                current = _dependency.ObservedInputs is { } observed
                    ? MySqlGraphObservedQueryPlan.Filter(current, _participation, observed, source: _source)
                    : MySqlGraphSourceQuery.Where(current, _participation);
            }

            return _owner?.Initialization is { } initialization
                ? initialization.Query(current)
                : current;
        }

        private void ReleasePosition()
        {
            _after?.Dispose();
            _after = null;

            if (_positionReserved)
            {
                _positionReserved = false;
                _frame.Execution.Release(1);
            }
        }

        private StringBuilder SelectCarrierSql(
            IReadOnlyList<GraphWorksetDescriptor.AddressField> fields
        )
        {
            var helper = _frame.Lease.Context.GetService<ISqlGenerationHelper>();
            var columns = fields
                .Select(field => $$"""
                    {{_table.Column(field.Origin, "p")}} AS {{
                        helper.DelimitIdentifier(field.Carrier.Name)
                    }}
                    """)
                .Distinct(StringComparer.Ordinal);

            return AppendFromSql(new StringBuilder("SELECT ").AppendJoin(", ", columns), _table, null);
        }

        private string Sql(
            List<MySqlGraphParameter> parameters,
            bool includePosition,
            IReadOnlyList<GraphWorksetDescriptor.AddressField>? carriers = null,
            IReadOnlyList<IProperty>? nativeProperties = null,
            bool indexed = true
        )
        {
            _scopePrefix ??= _owner?.TryRequireSourceScope(_source);
            var actual = _pointPrefix ?? _scopePrefix;

            if ((_address.Length != 0 && _pointPrefix is null && (_scopePrefix is null || !_scopeAddressPrepared))
                || (actual is null
                    && _source.GraphKey?.Properties.Count > 0))
            {
                throw Invariant("The current source has no exact native scoped or addressed acquisition.");
            }

            var selected = carriers is null
                ? SelectSql(_table, nativeProperties ?? _physicalProperties)
                : SelectCarrierSql(carriers);

            var sql = new StringBuilder(
                indexed
                    ? MySqlGraphSourceQuery.SqlRootLiteral(selected.ToString())
                    : selected.ToString()).Append(" WHERE (");

            var scope = true switch
            {
                _ when actual is null => "1 = 1",
                _ when indexed => actual.MatchSqlRoot(_frame, _table, parameters, "p"),
                _ => actual.Match(_frame, _table, parameters, "p"),
            };

            sql
                .Append(scope)
                .Append(')');

            if (_pointPrefix is null && _scopeAddressPrepared)
            {
                for (var index = 0; index < _address.Length; index++)
                {
                    var property = _address[index];
                    var column = _table.Column(property, "p");
                    sql
                        .Append(" AND (")
                        .Append(
                            indexed
                                ? MySqlGraphSourceQuery.SqlRootLiteral(column)
                                : column);

                    if (_values[index] is null)
                    {
                        sql.Append(" IS NULL)");
                    }
                    else
                    {
                        var ordinal = parameters.Count.ToString(CultureInfo.InvariantCulture);
                        var name = "guard" + ordinal;
                        parameters.Add(
                            new MySqlGraphParameter(
                                name,
                                property.GetRelationalTypeMapping(),
                                _values[index],
                                false));

                        sql
                            .Append(" = ")
                            .Append(
                                indexed
                                    ? $$"""{{{ordinal}}}"""
                                    : $$"""@{{name}}""")
                            .Append(')');
                    }
                }
            }

            if (_inputs is { } inputs)
            {
                inputs.RequireCurrent(_frame, _definition);
                var uses = _inputUses ?? throw Invariant("The current input row lost its captured native uses.");
                sql
                    .Append(" AND ")
                    .Append(
                        indexed
                            ? MySqlGraphSourceQuery.NativeInputSqlRootPredicate(_table, "p", inputs, uses, parameters)
                            : MySqlGraphSourceQuery.NativeInputPredicate(_table, "p", inputs, uses, parameters));
            }

            var intrinsic = indexed
                ? MySqlGraphSourceQuery.IntrinsicPresenceSqlRoot(_table, "p")
                : MySqlGraphSourceQuery.IntrinsicPresenceSql(_table, "p");

            if (intrinsic is { } presence)
            {
                sql
                    .Append(" AND (")
                    .Append(presence)
                    .Append(')');
            }

            if (includePosition && _after is not null)
            {
                _after.RequireCurrent(_frame, _source, _locator);
                sql
                    .Append(" AND ")
                    .Append(
                        indexed
                            ? AfterSqlRoot(_locator, _after, Column, parameters)
                            : AfterSql(_locator, _after, Column, parameters));
            }

            sql.Append(
                _locking is MySqlGraphWriterLock.Update
                    ? " FOR UPDATE"
                    : " LOCK IN SHARE MODE");

            return sql.ToString();

            string Column(
                IProperty property
            ) => _table.Column(property, "p");
        }

        /// <summary>Borrows an actual ready current cursor or native page without a new protection receipt.</summary>
        internal sealed class CurrentView
        {
            private readonly MySqlGraphWriteProtection.CurrentPage? _page;
            private readonly BoundRoot _root;

            private CurrentView(
                BoundRoot root
            )
            {
                _root = root;
            }

            private CurrentView(
                MySqlGraphWriteProtection.CurrentPage page
            )
            {
                _root = page.Root;
                _page = page;
            }

            internal MySqlGraphMutationScope Frame => _root._frame;
            internal GraphModelDescriptor Definition => _root._definition;
            internal GraphSourceDescriptor Source => _root._source;

            internal IQueryable Query
            {
                get
                {
                    RequireCurrent();

                    return _page is { } page
                        ? page.NativeRelation.Query
                        : _root.BuildCurrentQuery(includePosition: true);
                }
            }

            internal MySqlGraphNativeReadDependency Dependency
            {
                get
                {
                    RequireCurrent();

                    return _page is { } page
                        ? MySqlGraphNativeReadDependency.FromPoints(page.NativeRelation)
                        : _root.Dependency;
                }
            }

            internal MySqlGraphNativeColumnFacts.ProtectedColumns? SourceColumns
            {
                get
                {
                    RequireCurrent();

                    return _root.SourceColumns;
                }
            }

            internal MySqlGraphWriterLock Locking
            {
                get
                {
                    RequireCurrent();

                    return _root._locking;
                }
            }

            internal static CurrentView ForCursor(
                BoundRoot root
            )
            {
                var view = new CurrentView(root);
                view.RequireCurrent();

                return view;
            }

            internal static CurrentView ForPage(
                MySqlGraphWriteProtection.CurrentPage page
            )
            {
                var view = new CurrentView(page);
                view.RequireCurrent();

                return view;
            }

            /// <summary>Formats the original source's fixed native carriers and captured current predicates.</summary>
            internal string CarrierSql(
                List<MySqlGraphParameter> parameters,
                IReadOnlyList<GraphWorksetDescriptor.AddressField>? selected = null
            )
            {
                RequireCurrent();
                var fields = selected ?? GraphWorksetDescriptor.AddressFields(Definition, Source);

                if (selected is not null
                    && fields.Any(field => !_root._rawProperties.Contains(field.Origin)))
                {
                    throw Invariant("A current native carrier requires its actual selected source field.");
                }

                return _root.Sql(parameters, includePosition: _page is null, carriers: fields);
            }

            /// <summary>Formats only an actual observed target's source fields for a named native copy.</summary>
            internal string CopySourceSql(
                MySqlGraphObservedRelation.CopyTarget target,
                List<MySqlGraphParameter> parameters
            )
            {
                RequireCurrent();
                var page = _page ?? throw Invariant("A native observed copy requires an actual current page.");
                var binding = page.Owner.Protection.Binding;
                page.RequireCanonicalPurpose(target.Purpose);
                target.RequireCurrent(Frame, binding, page);
                var properties = target
                    .Fields
                    .Select(field => field.Origin)
                    .ToArray();

                if (properties.Length == 0
                    || properties.Any(property => !_root._physicalProperties.Contains(property)))
                {
                    throw Invariant("An observed copy requires the actual source's selected native columns.");
                }

                return _root.Sql(parameters, includePosition: false, nativeProperties: properties, indexed: false);
            }

            internal void RequireCurrent(
                MySqlGraphMutationScope frame,
                GraphModelDescriptor definition,
                GraphSourceDescriptor source
            )
            {
                if (!ReferenceEquals(frame, Frame)
                    || !ReferenceEquals(definition, Definition)
                    || !ReferenceEquals(source, Source))
                {
                    throw Invariant("The current view belongs to another actual frame, graph definition or source.");
                }

                RequireCurrent();
            }

            internal void RequireCurrent()
            {
                _root.RequireQueryEnvelope();
                var locator = _root._sourceLocator
                    ?? throw Invariant("A current view requires its actual complete native locator acquisition.");

                locator.RequireCurrent(Frame, _root._table);
                _root._scopePrefix?.RequireCurrent(Frame, _root._table);
                _root._pointPrefix?.RequireCurrent(Frame, _root._table);

                if ((_root._address.Length != 0
                        && _root._pointPrefix is null
                        && (_root._scopePrefix is null || !_root._scopeAddressPrepared))
                    || (_root._scopePrefix is null
                        && _root._pointPrefix is null
                        && Source.GraphKey?.Properties.Count > 0))
                {
                    throw Invariant("The current view lost its exact native scoped or addressed acquisition.");
                }

                if (_page is { } page)
                {
                    page.RequireRow(page.Owner, page[0]);
                    page.NativePage.RequireCurrent(Frame, Source);
                }
            }
        }

        /// <summary>Owns detached native coordinates under the root's one retained cursor reservation.</summary>
        private sealed class NativePosition : IReadOnlyList<object?>, IDisposable
        {
            private readonly MySqlGraphMutationScope _frame;
            private readonly MySqlGraphPhysicalSource.ProviderOperand?[] _operands;
            private readonly IProperty[] _properties;
            private readonly GraphSourceDescriptor _source;
            private bool _disposed;

            private NativePosition(
                MySqlGraphMutationScope frame,
                GraphSourceDescriptor source,
                IReadOnlyList<IProperty> locator
            )
            {
                _frame = frame;
                _source = source;
                _properties = locator.ToArray();
                _operands = new MySqlGraphPhysicalSource.ProviderOperand[locator.Count];
            }

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                Array.Clear(_operands);
            }

            public int Count => _properties.Length;

            public object? this[
                int index
            ] => _operands[index]
                ?? throw Invariant("The native source cursor has no completed observed coordinate.");

            public IEnumerator<object?> GetEnumerator()
            {
                for (var index = 0; index < Count; index++)
                {
                    yield return this[index];
                }
            }

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

            internal static NativePosition Capture(
                MySqlGraphMutationScope frame,
                GraphSourceDescriptor source,
                IReadOnlyList<IProperty> locator,
                MySqlGraphOrdinarySourceRead.Page page
            )
            {
                page.RequireCurrent(frame, source);

                return new NativePosition(frame, source, locator);
            }

            internal void MoveAfter(
                MySqlGraphOrdinarySourceRead.Page page
            )
            {
                RequireCurrent(_frame, _source, _properties);
                page.RequireCurrent(_frame, _source);

                if (page.Count == 0)
                {
                    throw Invariant("A native source cursor requires an actual final page row.");
                }

                for (var index = 0; index < _properties.Length; index++)
                {
                    _operands[index] = page
                        .ProviderOperand(page.Count - 1, _properties[index])
                        .Snapshot(_frame);
                }
            }

            internal void RequireCurrent(
                MySqlGraphMutationScope frame,
                GraphSourceDescriptor source,
                IReadOnlyList<IProperty> locator
            )
            {
                ObjectDisposedException.ThrowIf(_disposed, this);

                if (!ReferenceEquals(frame, _frame)
                    || !ReferenceEquals(source, _source)
                    || locator.Count != _properties.Length)
                {
                    throw Invariant("The native source cursor belongs to another actual frame or source.");
                }

                frame.Validate(frame.Execution.CancellationToken);

                for (var index = 0; index < locator.Count; index++)
                {
                    if (!ReferenceEquals(locator[index], _properties[index]))
                    {
                        throw Invariant("The native source cursor lost its complete actual locator.");
                    }

                    _operands[index]
                        ?.RequireCurrent(frame);
                }
            }
        }
    }

    /// <summary>Recognizes row-local predicate inputs without evaluating getters or translating filter SQL.</summary>
    private sealed class PredicateShape : ExpressionVisitor
    {
        private readonly IEntityType _metadata;

        public PredicateShape(
            IEntityType metadata
        )
        {
            _metadata = metadata;
            IsLocal = true;
            IsStable = true;
            OperationsQualified = true;
            Dependencies = [];
        }

        internal bool IsLocal { get; private set; }
        internal bool IsStable { get; private set; }
        internal bool OperationsQualified { get; private set; }
        internal IReadOnlyList<IEntityType> Dependencies { get; set; }

        protected override Expression VisitMember(
            MemberExpression node
        )
        {
            if ((node.Member.DeclaringType == typeof(DateTime) || node.Member.DeclaringType == typeof(DateTimeOffset))
                && node.Member.Name is "Now" or "UtcNow" or "Today")
            {
                // WHY: Row locks cannot stabilize a SQL clock that changes participation between pages.
                IsLocal = false;
                IsStable = false;
            }

            if (node.Expression is { } target
                && (_metadata.ClrType.IsAssignableFrom(target.Type)
                    || target.Type.IsAssignableFrom(_metadata.ClrType))
                && (_metadata.FindNavigation(node.Member.Name) is not null
                    || _metadata.FindSkipNavigation(node.Member.Name) is not null))
            {
                IsLocal = false;
            }

            return base.VisitMember(node);
        }

        protected override Expression VisitMethodCall(
            MethodCallExpression node
        )
        {
            if (node.Method.DeclaringType == typeof(EF)
                && node.Method.Name == nameof(EF.Property))
            {
                if (node.Arguments[1] is not ConstantExpression { Value: string name }
                    || _metadata.FindNavigation(name) is not null
                    || _metadata.FindSkipNavigation(name) is not null)
                {
                    IsLocal = false;
                }
            }
            else
            {
                var owner = node.Method.DeclaringType;

                if (owner != typeof(string)
                    && owner != typeof(Math)
                    && owner != typeof(MathF)
                    && owner != typeof(Convert)
                    && !(owner == typeof(DbFunctionsExtensions)
                        && node.Method.Name == nameof(DbFunctionsExtensions.Like)))
                {
                    IsLocal = false;
                    OperationsQualified &= owner == typeof(Queryable)
                        || owner == typeof(Enumerable)
                        || owner == typeof(EntityFrameworkQueryableExtensions)
                        || (owner == typeof(DbContext) && node.Method.Name == nameof(DbContext.Set));
                }
            }

            return base.VisitMethodCall(node);
        }
    }
}
