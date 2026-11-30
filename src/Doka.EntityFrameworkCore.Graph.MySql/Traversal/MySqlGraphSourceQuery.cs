namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Builds actual typed/shared EF roots and narrow server-side query composition.</summary>
internal static class MySqlGraphSourceQuery
{
    private static readonly ConditionalWeakTable<IEntityType, RootFactory> s_roots = new();
    private static readonly MethodInfo s_whereMethod = QueryMethod(nameof(Queryable.Where), 1, 2);
    private static readonly MethodInfo s_selectMethod = QueryMethod(nameof(Queryable.Select), 2, 2);

    // WHY: The EF Core or BCL member this mirrors declares object in its signature.
    private static readonly MethodInfo s_propertyMethod =
        ((MethodCallExpression)((Expression<Func<object, object>>)(row => EF.Property<object>(row, string.Empty)))
            .Body).Method.GetGenericMethodDefinition();

    internal static IQueryable Root(
        DbContext context,
        GraphSourceDescriptor source,
        GraphInstanceKey graphKey
    ) => Root(Root(context, source.Metadata), source, graphKey);

    /// <summary>Applies the same scope and source predicates to an actual preselected EF root.</summary>
    internal static IQueryable Root(
        IQueryable root,
        GraphSourceDescriptor source,
        GraphInstanceKey graphKey
    ) => SourceFilters(ScopeOnly(root, source, graphKey), source);

    /// <summary>Applies only the existing complete graph scope to an actual caller-owned EF root.</summary>
    internal static IQueryable ScopeOnly(
        IQueryable root,
        GraphSourceDescriptor source,
        GraphInstanceKey graphKey
    )
    {
        var row = Expression.Parameter(source.Metadata.ClrType, "row");
        Expression predicate = Expression.Constant(true);

        if (source.GraphKey is { } scope)
        {
            predicate = MySqlGraphProjection.EqualComponents(
                scope,
                row,
                graphKey.Split(scope));
        }

        return Where(root, Expression.Lambda(predicate, row));
    }

    /// <summary>Applies only declared source filters to an actual caller-owned EF root.</summary>
    internal static IQueryable SourceFilters(
        IQueryable root,
        GraphSourceDescriptor source
    )
    {
        var row = Expression.Parameter(source.Metadata.ClrType, "sourceFilter");
        Expression predicate = Expression.Constant(true);

        // WHY: SourceFilters folds source.Roles operands into the native expression tree in their current order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < source.Roles.Count; index++)
        {
            var role = source.Roles[index];

            if (role.Kind is GraphRoleKind.SourceFilter
                && role.Expression is { } filter)
            {
                predicate = Expression.AndAlso(predicate, MySqlGraphProjection.Apply(filter, row));
            }
        }

        return Where(root, Expression.Lambda(predicate, row));
    }

    /// <summary>Retains virtual graph coordinates when the mapped scope is already natively bounded.</summary>
    internal static IQueryable LiteralScope(
        IQueryable root,
        GraphSourceDescriptor source,
        GraphInstanceKey graphKey
    )
    {
        if (source.GraphKey is not { } key
            || key.Components.All(component => component.Literal is null))
        {
            return root;
        }

        var values = graphKey.Split(key);

        if (values.Length != key.Components.Count)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "The complete key does not match its declared canonical coordinate count.");
        }

        var row = Expression.Parameter(source.Metadata.ClrType, "literalScope");
        Expression predicate = Expression.Constant(true);

        for (var index = 0; index < key.Components.Count; index++)
        {
            var component = key.Components[index];

            if (component.Literal is not { } literal)
            {
                continue;
            }

            predicate = Expression.AndAlso(
                predicate,
                MySqlGraphProjection.EqualLiterals(
                    Expression.Constant(literal.Value, component.ClrType),
                    MySqlGraphProjection.Parameter(values[index], component.ClrType)));
        }

        return Where(root, Expression.Lambda(predicate, row));
    }

    internal static IQueryable Root(
        DbContext context,
        IEntityType metadata
    ) => s_roots
        .GetValue(metadata, static entity => new RootFactory(entity))
        .Create(context);

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Starts FromSql at the real typed or named DbSet before composing any query operators.</summary>
    internal static IQueryable SqlRoot(
        DbContext context,
        IEntityType metadata,
        string sql,
        object[] parameters
    ) => s_roots
        .GetValue(metadata, static entity => new RootFactory(entity))
        .CreateSql(context, sql, parameters);

    /// <summary>Escapes literal SQL text before separately constructed FromSql parameter slots are added.</summary>
    internal static string SqlRootLiteral(
        string text
    ) => text
        .Replace("{", "{{", StringComparison.Ordinal)
        .Replace("}", "}}", StringComparison.Ordinal);

    /// <summary>Renders only the intrinsic row presence selected by the shared physical mapping authority.</summary>
    internal static string? IntrinsicPresenceSqlRoot(
        MySqlGraphMutationTable table,
        string alias
    ) => IntrinsicPresenceCore(table, alias, indexed: true);

    /// <summary>Uses native SQL literals for the same qualified intrinsic row-presence condition.</summary>
    internal static string? IntrinsicPresenceSql(
        MySqlGraphMutationTable table,
        string alias
    ) => IntrinsicPresenceCore(table, alias, indexed: false);

    private static string? IntrinsicPresenceCore(
        MySqlGraphMutationTable table,
        string alias,
        bool indexed
    )
    {
        var condition = table.Presence;

        if (condition.Required.Count == 0
            && condition.AnyNonNull.Count == 0)
        {
            return null;
        }

        // WHY: FromSql's default mapping can erase actual optional-table nullability. Native
        // predicates retain EF's selected presence condition before that model simplification.
        var required = condition.Required.Count == 0
            ? null
            : string.Join(" AND ", condition.Required.Select(NotNull));

        var any = condition.AnyNonNull.Count == 0
            ? null
            : $$"""({{string.Join(" OR ", condition.AnyNonNull.Select(NotNull))}})""";

        return true switch
        {
            _ when required is null => any,
            _ when any is null => required,
            _ => $$"""({{required}}) AND {{any}}""",
        };

        string NotNull(
            IReadOnlyProperty property
        )
        {
            var column = table.Column((IProperty)property, alias);

            return $$"""
                {{
                    (indexed
                        ? SqlRootLiteral(column)
                        : column)
                }} IS NOT NULL
                """;
        }
    }

    /// <summary>Intersects an ordinary source with finite native constraints without granting row uniqueness.</summary>
    internal static IQueryable NativeInputRoot(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphSourceDescriptor source,
        IQueryable ordinaryRoot,
        MySqlGraphNativeReadDependency.RowInputs inputs,
        IReadOnlyList<(int Input, IProperty Property)> uses
    )
    {
        inputs.RequireCurrent(frame, binding.Descriptor);
        inputs.Dependency.RequireQueryProvider(ordinaryRoot.Provider);

        if (!ReferenceEquals(binding.Context, frame.Lease.Context)
            || ordinaryRoot.ElementType != source.Metadata.ClrType
            || binding.Descriptor.Sources.All(candidate => !ReferenceEquals(candidate, source)))
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "A native input root requires its actual bound source and ordinary query provider.");
        }

        var table = new MySqlGraphMutationTable(
            source.Metadata,
            binding.Context.GetService<ISqlGenerationHelper>());

        var parameters = new List<MySqlGraphParameter>(uses.Count);
        var predicate = NativeInputSqlRootPredicate(table, "p", inputs, uses, parameters);

        if (IntrinsicPresenceSqlRoot(table, "p") is { } presence)
        {
            predicate = $$"""({{presence}}) AND ({{predicate}})""";
        }

        var sqlRootLiteralSql = SqlRootLiteral(
            MySqlGraphWriterSourceQuery
                .SelectSql(table, table.Properties)
                .ToString());

        var predicateSql = predicate;

        var sql = $$"""
            {{sqlRootLiteralSql}} WHERE {{predicateSql}}
            """;

        var native = SqlRoot(binding.Context, source.Metadata, sql, NativeParameters(frame.Lease, parameters));
        var row = Expression.Parameter(ordinaryRoot.ElementType, "ordinaryNativeInput");
        var point = Expression.Parameter(native.ElementType, "nativeInputPoint");
        Expression match = Expression.Constant(true);

        var locatorProperties = Locator(source);

        // WHY: Fold native input locator equalities in declared physical key order while retaining the native query
        // root.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var propertyIndex = 0; propertyIndex < locatorProperties.Count; propertyIndex++)
        {
            var property = locatorProperties[propertyIndex];

            match = Expression.AndAlso(
                match,
                MySqlGraphProjection.Equal(
                    MySqlGraphProjection.Property(row, property),
                    MySqlGraphProjection.Property(point, property)));
        }

        return Where(ordinaryRoot, Expression.Lambda(Any(native, Expression.Lambda(match, point)), row));
    }

    /// <summary>Constrains only the actual published operation using its certified copied field domains.</summary>
    internal static IQueryable NativeObservedInputRoot(
        MySqlGraphObservedRelation relation,
        MySqlGraphNativeReadDependency.RowInputs inputs,
        IReadOnlyList<(int Input, IProperty Property)> uses
    )
    {
        RequireObservedInputs(relation, inputs);

        // WHY: Match each declared observed-input use to its copied field before building the native input query.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < uses.Count; index++)
        {
            _ = ObservedInputField(relation, inputs, uses[index]);
        }

        var root = relation.QueryNativeInputs(inputs, uses);
        inputs.Dependency.RequireQueryProvider(root.Provider);
        RequireObservedInputs(relation, inputs);

        return root;
    }

    /// <summary>Formats copied-field constraints inside the same privately owned operation root.</summary>
    internal static string NativeObservedInputSqlRootPredicate(
        MySqlGraphObservedRelation relation,
        MySqlGraphNativeReadDependency.RowInputs inputs,
        IReadOnlyList<(int Input, IProperty Property)> uses,
        List<MySqlGraphParameter> parameters
    )
    {
        RequireObservedInputs(relation, inputs);

        if (uses.Count == 0)
        {
            return "1 = 1";
        }

        var sql = relation.Binding.Context.GetService<ISqlGenerationHelper>();
        var domains = relation.Domains;
        var clauses = new string[uses.Count];

        for (var index = 0; index < uses.Count; index++)
        {
            var use = uses[index];
            var field = ObservedInputField(relation, inputs, use);
            _ = domains.RequireField(
                relation.Frame,
                relation.Binding,
                domains.Table,
                relation.Layout,
                field.Origin,
                field.Carrier);

            // WHY: The certified carrier is compared natively; its input keeps the original source recipe.
            clauses[index] = NativeInputClause(
                sql.DelimitIdentifier(field.Carrier.Name),
                inputs,
                use,
                parameters,
                indexed: true);
        }

        RequireObservedInputs(relation, inputs);

        return clauses.Length == 0
            ? "1 = 1"
            : string.Join(" AND ", clauses);
    }

    private static void RequireObservedInputs(
        MySqlGraphObservedRelation relation,
        MySqlGraphNativeReadDependency.RowInputs inputs
    )
    {
        var frame = relation.Frame;
        var binding = relation.Binding;
        relation.RequireCurrent(frame, binding.Descriptor);
        inputs.RequireCurrent(frame, binding.Descriptor);

        if (!ReferenceEquals(binding.Context, frame.Lease.Context)
            || binding.Descriptor.Sources.All(source => !ReferenceEquals(source, relation.Layout.Source)))
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "An observed native input requires its actual captured source and binding.");
        }
    }

    private static GraphWorksetDescriptor.AddressField ObservedInputField(
        MySqlGraphObservedRelation relation,
        MySqlGraphNativeReadDependency.RowInputs inputs,
        (int Input, IProperty Property) use
    )
    {
        var field = relation.Layout.Fields.SingleOrDefault(candidate => ReferenceEquals(
            candidate.Origin,
            use.Property));

        if (field is null
            || !ReferenceEquals(
                inputs.Operand(use.Input)
                    .Property,
                use.Property))
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "An observed input requires its exact original source property and native operand.");
        }

        return field;
    }

    /// <summary>Renders native coordinate constraints from the actual borrowed input recipes.</summary>
    internal static string NativeInputPredicate(
        MySqlGraphMutationTable table,
        string alias,
        MySqlGraphNativeReadDependency.RowInputs inputs,
        IReadOnlyList<(int Input, IProperty Property)> uses,
        List<MySqlGraphParameter> parameters
    ) => NativeInputCore(table, alias, inputs, uses, parameters, indexed: false);

    /// <summary>Uses indexed FromSql slots for the same native coordinate constraints.</summary>
    internal static string NativeInputSqlRootPredicate(
        MySqlGraphMutationTable table,
        string alias,
        MySqlGraphNativeReadDependency.RowInputs inputs,
        IReadOnlyList<(int Input, IProperty Property)> uses,
        List<MySqlGraphParameter> parameters
    ) => NativeInputCore(table, alias, inputs, uses, parameters, indexed: true);

    private static string NativeInputCore(
        MySqlGraphMutationTable table,
        string alias,
        MySqlGraphNativeReadDependency.RowInputs inputs,
        IReadOnlyList<(int Input, IProperty Property)> uses,
        List<MySqlGraphParameter> parameters,
        bool indexed
    )
    {
        inputs.RequireCurrent();
        var clauses = new string[uses.Count];

        for (var index = 0; index < uses.Count; index++)
        {
            var use = uses[index];

            if (table.Properties.All(property => !ReferenceEquals(property, use.Property)))
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    "A native input constraint requires its actual mapped destination property.");
            }

            clauses[index] = NativeInputClause(table.Column(use.Property, alias), inputs, use, parameters, indexed);
        }

        return clauses.Length == 0
            ? "1 = 1"
            : string.Join(" AND ", clauses);
    }

    private static string NativeInputClause(
        string column,
        MySqlGraphNativeReadDependency.RowInputs inputs,
        (int Input, IProperty Property) use,
        List<MySqlGraphParameter> parameters,
        bool indexed
    )
    {
        var ordinal = parameters.Count.ToString(CultureInfo.InvariantCulture);
        var name = "source_address_" + ordinal;
        parameters.Add(
            inputs
                .Operand(use.Input)
                .Parameter(use.Property, name));

        if (indexed)
        {
            column = SqlRootLiteral(column);
        }

        // WHY: These are native comparison recipes, not decoded model values or CLR identity.
        return $$"""
            ({{column}} <=> {{
                (indexed
                    ? $$"""{{{ordinal}}}"""
                    : $$"""@{{name}}""")
            }})
            """;
    }

    internal static IQueryable Where(
        IQueryable source,
        LambdaExpression predicate
    ) => source.Provider.CreateQuery(
        Expression.Call(
            s_whereMethod.MakeGenericMethod(source.ElementType),
            source.Expression,
            Expression.Quote(predicate)));

    internal static IQueryable<T> Select<T>(
        IQueryable source,
        LambdaExpression selector
    ) => source.Provider.CreateQuery<T>(
        Expression.Call(
            s_selectMethod.MakeGenericMethod(source.ElementType, typeof(T)),
            source.Expression,
            Expression.Quote(selector)));

    internal static Expression Any(
        IQueryable source,
        LambdaExpression? predicate = null
    ) => predicate is null
        ? Expression.Call(typeof(Queryable), nameof(Queryable.Any), [source.ElementType], source.Expression)
        : Expression.Call(
            typeof(Queryable),
            nameof(Queryable.Any),
            [source.ElementType],
            source.Expression,
            Expression.Quote(predicate));

    internal static Expression First(
        IQueryable source,
        LambdaExpression selector
    )
    {
        var selected = Expression.Call(
            s_selectMethod.MakeGenericMethod(source.ElementType, selector.ReturnType),
            source.Expression,
            Expression.Quote(selector));

        return Expression.Call(typeof(Queryable), nameof(Queryable.FirstOrDefault), [selector.ReturnType], selected);
    }

    internal static IQueryable Ordered(
        IQueryable source,
        IReadOnlyList<IProperty> locator
    )
    {
        for (var index = 0; index < locator.Count; index++)
        {
            var row = Expression.Parameter(source.ElementType, "ordered");
            var property = MySqlGraphProjection.Property(row, locator[index]);
            var selector = Expression.Lambda(property, row);
            source = source.Provider.CreateQuery(
                Expression.Call(
                    typeof(Queryable),
                    index == 0
                        ? nameof(Queryable.OrderBy)
                        : nameof(Queryable.ThenBy),
                    [source.ElementType, property.Type],
                    source.Expression,
                    Expression.Quote(selector)));
        }

        return source;
    }

    /// <summary>Orders a bounded native page by its already validated operational correspondence.</summary>
    internal static IQueryable Ordered(
        IQueryable source,
        LambdaExpression selector
    ) => source.Provider.CreateQuery(
        Expression.Call(
            typeof(Queryable),
            nameof(Queryable.OrderBy),
            [source.ElementType, selector.ReturnType],
            source.Expression,
            Expression.Quote(selector)));

    internal static IReadOnlyList<IProperty> Locator(
        GraphSourceDescriptor source
    ) => source.Metadata.FindPrimaryKey()
            ?.Properties
        ?? source
            .Metadata
            .GetKeys()
            .FirstOrDefault()
            ?.Properties
        ?? throw new GraphQueryException(
            GraphQueryFailureReason.UnsupportedCombination,
            "The graph source needs a complete mapped physical locator for bounded stable reading.");

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Creates already mapped native parameters exactly once for a predeclared SQL root.</summary>
    internal static object[] NativeParameters(
        MySqlGraphSession session,
        IReadOnlyList<MySqlGraphParameter> parameters
    ) => NativeParameters(session.Connection.DbConnection, parameters);

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Uses the same native parameter materializer on an already owned mutation lease.</summary>
    internal static object[] NativeParameters(
        MySqlGraphSessionLease lease,
        IReadOnlyList<MySqlGraphParameter> parameters
    )
    {
        lease.ValidateNativeTransaction();

        return NativeParameters(lease.Connection.DbConnection, parameters);
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static object[] NativeParameters(
        DbConnection connection,
        IReadOnlyList<MySqlGraphParameter> parameters
    )
    {
        using var command = connection.CreateCommand();
        var result = new object[parameters.Count];

        for (var index = 0; index < result.Length; index++)
        {
            var parameter = parameters[index];
            result[index] = MySqlGraphCommand.BindNativeParameter(command, parameter);
        }

        return result;
    }

    /// <summary>
    /// Matches an owned bounded address batch using native property predicates, without public key encoding.
    /// </summary>
    internal static IQueryable Addresses(
        IQueryable source,
        IReadOnlyList<IProperty> properties,
        IReadOnlyList<MySqlGraphCandidate> candidates
    )
    {
        var row = Expression.Parameter(source.ElementType, "original");
        Expression predicate = Expression.Constant(false);

        // WHY: Addresses folds candidates operands into the native expression tree in their current order.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var candidateIndex = 0; candidateIndex < candidates.Count; candidateIndex++)
        {
            predicate = Expression.OrElse(predicate, Address(row, properties, candidates[candidateIndex]));
        }

        return Where(source, Expression.Lambda(predicate, row));
    }

    /// <summary>Matches one complete native physical address through its actual mapped scalar properties.</summary>
    internal static Expression Address(
        Expression row,
        IReadOnlyList<IProperty> properties,
        MySqlGraphCandidate candidate
    )
    {
        Expression match = Expression.Constant(true);

        for (var component = 0; component < properties.Count; component++)
        {
            match = Expression.AndAlso(
                match,
                MySqlGraphProjection.Equal(
                    MySqlGraphProjection.Property(row, properties[component]),
                    MySqlGraphProjection.Parameter(candidate.Locator[component], properties[component].ClrType)));
        }

        return match;
    }

    private static MethodInfo QueryMethod(
        string name,
        int genericCount,
        int delegateArguments
    ) => typeof(Queryable)
        .GetMethods()
        .Single(method => method.Name == name
            && method.IsGenericMethodDefinition
            && method.GetGenericArguments()
                .Length
            == genericCount
            && method.GetParameters()
                .Length
            == 2
            && method
                .GetParameters()[1].ParameterType
                .IsGenericType
            && method
                .GetParameters()[1]
                .ParameterType
                .GetGenericArguments()[0].IsGenericType
            && method
                .GetParameters()[1]
                .ParameterType
                .GetGenericArguments()[0]
                .GetGenericArguments()
                .Length
            == delegateArguments);

    /// <summary>Remaps only one actual source occurrence's scalar operands to its declared observed fields.</summary>
    internal static Expression RemapObserved(
        GraphObservedRelationLayout layout,
        ParameterExpression originalRow,
        ParameterExpression carrierRow,
        Expression body
    )
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(originalRow);
        ArgumentNullException.ThrowIfNull(carrierRow);
        ArgumentNullException.ThrowIfNull(body);

        if (ReferenceEquals(originalRow, carrierRow)
            || originalRow.Type != layout.Source.Metadata.ClrType
            || layout.Fields.Count == 0
            || carrierRow.Type != layout.Fields[0].Carrier.DeclaringType.ClrType)
        {
            throw ObservedOperandFailure("An observed operand requires its actual source and carrier row types.");
        }

        return new ObservedOperands(layout, originalRow, carrierRow).Visit(body)
            ?? throw ObservedOperandFailure("An observed scalar expression lost its actual body.");
    }

    private static GraphQueryException ObservedOperandFailure(
        string message
    ) => new(GraphQueryFailureReason.QualificationUndetermined, message);

    private sealed class ObservedOperands : ExpressionVisitor
    {
        private readonly ParameterExpression _carrierRow;
        private readonly GraphObservedRelationLayout _layout;
        private readonly ParameterExpression _originalRow;

        public ObservedOperands(
            GraphObservedRelationLayout layout,
            ParameterExpression originalRow,
            ParameterExpression carrierRow
        )
        {
            _layout = layout;
            _originalRow = originalRow;
            _carrierRow = carrierRow;
        }

        protected override Expression VisitMethodCall(
            MethodCallExpression node
        )
        {
            if (node.Method.IsGenericMethod
                && node.Method.GetGenericMethodDefinition() == s_propertyMethod
                && IsOriginal(node.Arguments[0]))
            {
                if (node.Arguments[1] is ConstantExpression { Value: string name }
                    && _layout.Source.Metadata.FindProperty(name) is { } property)
                {
                    return Read(property, node.Type);
                }

                throw ObservedOperandFailure("An observed property read lost its exact declared source field.");
            }

            return base.VisitMethodCall(node);
        }

        protected override Expression VisitMember(
            MemberExpression node
        )
        {
            if (IsOriginal(node.Expression))
            {
                var property = _layout
                    .Source
                    .Metadata
                    .GetProperties()
                    .SingleOrDefault(candidate =>
                        SameMember(candidate.PropertyInfo, node.Member)
                        || SameMember(candidate.FieldInfo, node.Member));

                return property is null
                    ? throw ObservedOperandFailure("An observed member is not an actual mapped source scalar.")
                    : Read(property, node.Type);
            }

            return base.VisitMember(node);
        }

        protected override Expression VisitParameter(
            ParameterExpression node
        ) => ReferenceEquals(node, _originalRow)
            ? throw ObservedOperandFailure("An observed expression cannot retain the supplied original entity.")
            : node;

        private Expression Read(
            IProperty origin,
            Type expected
        )
        {
            var field = _layout.Fields.SingleOrDefault(candidate => ReferenceEquals(candidate.Origin, origin));

            if (field is null
                || expected != origin.ClrType)
            {
                throw ObservedOperandFailure("An observed scalar has no exact source field and model type.");
            }

            var value = MySqlGraphProjection.Property(_carrierRow, field.Carrier);

            if (value.Type == expected)
            {
                return value;
            }

            // WHY: Address metadata lifts physical NULL transport for a required model scalar.
            // The original operand type is restored without invoking a converter or changing its domain.
            if (Nullable.GetUnderlyingType(value.Type) == expected
                || Nullable.GetUnderlyingType(expected) == value.Type)
            {
                return Expression.Convert(value, expected);
            }

            throw ObservedOperandFailure("An observed carrier differs from its actual model scalar's NULL shape.");
        }

        private bool IsOriginal(
            Expression? expression
        )
        {
            while (expression is UnaryExpression { NodeType: ExpressionType.Convert, Method: null } conversion
                && conversion.Type.IsAssignableFrom(conversion.Operand.Type))
            {
                expression = conversion.Operand;
            }

            return ReferenceEquals(expression, _originalRow);
        }

        // WHY: An inherited lookup can return a different reflected wrapper for the same declared member.
        // Neither a matching name nor a property/field from another declaring type identifies that operand.
        private static bool SameMember(
            MemberInfo? actual,
            MemberInfo requested
        ) => actual is not null
            && actual.MemberType == requested.MemberType
            && actual.DeclaringType == requested.DeclaringType
            && actual.HasSameMetadataDefinitionAs(requested);
    }

    /// <summary>Preserves typed native scalars and per-row construction of structured declaration values.</summary>
    internal sealed class ScalarProjection : ExpressionVisitor
    {
        private readonly ITypeMappingSource _mappings;
        private readonly Expression _ordinal;

        public ScalarProjection(
            Expression ordinal,
            ITypeMappingSource mappings
        )
        {
            _ordinal = ordinal;
            _mappings = mappings;
        }

        internal Expression Shape(
            Expression value
        ) => PerRow(Visit(value));

        protected override Expression VisitNew(
            NewExpression node
        )
        {
            if (!ClientStructure(node.Type))
            {
                return base.VisitNew(node);
            }

            var arguments = new Expression[node.Arguments.Count];

            for (var index = 0; index < arguments.Length; index++)
            {
                arguments[index] = PerRow(Visit(node.Arguments[index]));
            }

            return node.Update(arguments);
        }

        protected override Expression VisitConditional(
            ConditionalExpression node
        )
        {
            if (!ClientStructure(node.Type))
            {
                return base.VisitConditional(node);
            }

            // WHY: A TIME literal inside SQL CASE is a string-valued result and can discard
            // sub-microsecond ticks. Typed client branches keep constants exact while mapped
            // property branches still materialize through their actual native scalar mapping.
            return node.Update(Visit(node.Test), PerRow(Visit(node.IfTrue)), PerRow(Visit(node.IfFalse)));
        }

        protected override Expression VisitUnary(
            UnaryExpression node
        )
        {
            if (node.NodeType is ExpressionType.Convert or ExpressionType.ConvertChecked
                && node.Type == typeof(TimeSpan?)
                && node.Operand.Type == typeof(TimeSpan))
            {
                // WHY: EF can translate the lift before visiting its literal operand. Binding
                // that typed operand to the current row keeps exact ticks out of a SQL TIME literal.
                return node.Update(PerRow(Visit(node.Operand)));
            }

            return base.VisitUnary(node);
        }

        protected override Expression VisitConstant(
            ConstantExpression node
        )
        {
            if (node.Value is not null
                && _mappings.FindMapping(node.Type) is null
                && (node.Type.IsValueType
                    || node.Value is GraphRecurrence
                        or GraphCalendarPattern
                        or GraphCalendarWindow
                        or GraphClockResolution))
            {
                // WHY: Closed immutable declarations are query parameters, not unmapped objects
                // retained by EF's compiled projection. The client-constant guard is not disabled.
                return MySqlGraphProjection.Parameter(node.Value, node.Type);
            }

            return node;
        }

        protected override Expression VisitDefault(
            DefaultExpression node
        ) => node.Type.IsValueType
            && _mappings.FindMapping(node.Type) is null
                ? MySqlGraphProjection.Parameter(Activator.CreateInstance(node.Type), node.Type)
                : node;

        private bool ClientStructure(
            Type type
        ) => (Nullable.GetUnderlyingType(type) ?? type) == typeof(TimeSpan)
            || _mappings.FindMapping(type) is null;

        private MemberExpression PerRow(
            Expression value
        )
        {
            var type = typeof(Scalar<>).MakeGenericType(value.Type);
            var constructor = type.GetConstructor([typeof(int), value.Type])
                ?? throw new InvalidOperationException("The typed native scalar projector has no constructor.");

            return Expression.Property(Expression.New(constructor, _ordinal, value), nameof(Scalar<>.Value));
        }
    }

    /// <summary>Owns a typed client projection bound to an actual native page witness.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private readonly struct Scalar<T>
    {
        /// <summary>Checks source correspondence before exposing a literal or mapped model scalar.</summary>
        /// <remarks>The typed projector reflects this constructor before emitting its row-bound creation.</remarks>

        // WHY: PerRow reflects this exact public constructor when emitting the typed scalar expression.
        // ReSharper disable once UnusedMember.Local
        public Scalar(
            int ordinal,
            T value
        )
        {
            if (ordinal < 0)
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    "A native scalar projection has no actual current page witness.");
            }

            Value = value;
        }

        /// <summary>Gets the typed value after its actual EF mapping or client declaration construction.</summary>
        public T Value { get; }
    }

    private sealed class RootFactory
    {
        private readonly IEntityType _metadata;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private Func<DbContext, string, object[], IQueryable>? _createSql;

        // WHY: This is an identity token whose owner type differs per caller; it is only compared by reference.
        private object? _sqlGate;

        internal RootFactory(
            IEntityType metadata
        )
        {
            _metadata = metadata;
            var context = Expression.Parameter(typeof(DbContext), "context");
            var set = Set(context);
            var root = Expression.Call(
                typeof(EntityFrameworkQueryableExtensions),
                nameof(EntityFrameworkQueryableExtensions.AsNoTracking),
                [metadata.ClrType],
                set);

            Create = Expression
                .Lambda<Func<DbContext, IQueryable>>(root, context)
                .Compile();
        }

        internal Func<DbContext, IQueryable> Create { get; }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal IQueryable CreateSql(
            DbContext context,
            string sql,
            object[] parameters
        )
        {
            var factory = Volatile.Read(ref _createSql);

            if (factory is null)
            {
                // WHY: Ordinary graph reads neither compile nor allocate the optional writer delegate or gate.
                var gate = LazyInitializer.EnsureInitialized(ref _sqlGate, static () => new object());

                lock (gate)
                {
                    factory = _createSql;

                    if (factory is null)
                    {
                        factory = CompileSql();
                        Volatile.Write(ref _createSql, factory);
                    }
                }
            }

            return factory(context, sql, parameters);
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private Func<DbContext, string, object[], IQueryable> CompileSql()
        {
            var context = Expression.Parameter(typeof(DbContext), "context");
            var sql = Expression.Parameter(typeof(string), "sql");
            var parameters = Expression.Parameter(typeof(object[]), "parameters");
            Expression native = Expression.Call(
                typeof(RelationalQueryableExtensions),
                nameof(RelationalQueryableExtensions.FromSqlRaw),
                [_metadata.ClrType],
                Set(context),
                sql,
                parameters);

            native = Expression.Call(
                typeof(EntityFrameworkQueryableExtensions),
                nameof(EntityFrameworkQueryableExtensions.AsNoTracking),
                [_metadata.ClrType],
                native);

            native = Expression.Call(
                typeof(EntityFrameworkQueryableExtensions),
                nameof(EntityFrameworkQueryableExtensions.IgnoreAutoIncludes),
                [_metadata.ClrType],
                native);

            // WHY: Keep the actual DbSet expression until FromSqlRaw has been built. A composed
            // no-tracking IQueryable is not a DbSet and cannot be cast back into a valid native root.

            return Expression
                .Lambda<Func<DbContext, string, object[], IQueryable>>(
                    native,
                    context,
                    sql,
                    parameters)
                .Compile();
        }

        private MethodCallExpression Set(
            ParameterExpression context
        )
        {
            var method = typeof(DbContext)
                .GetMethods()
                .Single(candidate => candidate is { Name: nameof(DbContext.Set), IsGenericMethodDefinition: true }
                    && candidate.GetParameters()
                        .Length
                    == (_metadata.HasSharedClrType
                        ? 1
                        : 0))
                .MakeGenericMethod(_metadata.ClrType);

            return _metadata.HasSharedClrType
                ? Expression.Call(context, method, Expression.Constant(_metadata.Name))
                : Expression.Call(context, method);
        }
    }
}
