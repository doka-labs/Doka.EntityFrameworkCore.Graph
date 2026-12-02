namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphSourceQuery
{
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
}
