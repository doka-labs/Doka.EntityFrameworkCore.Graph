namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphModelValidator
{
    internal static HashSet<IConventionProperty> ControlledProperties(
        GraphBoundSource source
    )
    {
        var result = new HashSet<IConventionProperty>();

        foreach (var key in new[] { source.GraphKey, source.Key, source.SourceKey, source.TargetKey })
        {
            if (key is not null)
            {
                result.UnionWith(key.Properties);
            }
        }

        if (source.EdgeKind is not null)
        {
            result.Add(source.EdgeKind);
        }

        foreach (var role in source.Roles.Where(role => role.Kind is GraphRoleKind.Version
            or GraphRoleKind.Incarnation
            or GraphRoleKind.WindowNodeOwner
            or GraphRoleKind.WindowEdgeOwner
            or GraphRoleKind.WindowRuleOwner
            or GraphRoleKind.RecurrenceNodeOwner
            or GraphRoleKind.RecurrenceEdgeOwner
            or GraphRoleKind.RecurrenceRuleKey
            or GraphRoleKind.DurationEdgeOwner))
        {
            result.UnionWith(role.Properties);
        }

        return result;
    }

    internal static bool HasDefault(
        IReadOnlyProperty property
    ) => property.FindAnnotation("Relational:DefaultValue") is not null
        || property.GetDefaultValueSql() is not null
        || property.GetComputedColumnSql() is not null;

    private static void ValidateOwnedRow(
        GraphBoundSource source
    )
    {
        var supplied = SuppliedCreationProperties(source);

        foreach (var property in source.EntityType.GetProperties())
        {
            if (property is { IsNullable: false, ValueGenerated: ValueGenerated.Never }
                && !HasDefault(property)
                && !supplied.Contains(property))
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.RequiredValueMissing,
                    $"Owned source '{source.EntityType.Name}' cannot supply required property '{property.Name}'.");
            }
        }
    }

    /// <summary>Counts selected write destinations, never dependencies merely read by filters or projections.</summary>
    internal static HashSet<IConventionProperty> SuppliedCreationProperties(
        GraphBoundSource source
    )
    {
        var result = ControlledProperties(source);

        foreach (var role in source.Roles.Where(role => role.Kind is GraphRoleKind.DataAssignment
            or GraphRoleKind.ValidityStart
            or GraphRoleKind.ValidityEnd
            or GraphRoleKind.ValidityPresence
            or GraphRoleKind.DurationStart
            or GraphRoleKind.DurationEnd
            or GraphRoleKind.DurationKind
            or GraphRoleKind.DurationBase
            or GraphRoleKind.DurationOrigin
            or GraphRoleKind.DurationChange
            or GraphRoleKind.DurationElapsed))
        {
            result.UnionWith(role.Properties);
        }

        return result;
    }

    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    internal static void ValidateCapture(
        object? value
    )
    {
        if (value is LambdaExpression expression)
        {
            new CaptureVisitor()
                .Visit(expression);

            return;
        }

        ValidateCapturedValue(value, new HashSet<object>(ReferenceEqualityComparer.Instance));
    }

    /// <summary>Checks selected mapping expressions before converter or comparer callbacks are invoked.</summary>
    /// <param name="property">The actual mapped property selected by a graph role.</param>
    /// <param name="mapping">
    /// The optional effective mapping, including provider callbacks absent from explicit property configuration.
    /// </param>
    /// <remarks>Inspects captures without invoking callbacks or captured property getters.</remarks>
    internal static void ValidateSelectedMapping(
        IReadOnlyProperty property,
        CoreTypeMapping? mapping = null
    )
    {
        foreach (var converter in new[] { property.GetValueConverter(), mapping?.Converter }.OfType<ValueConverter>())
        {
            ValidateSelectedConverter(converter);
        }

        foreach (var comparer in new[]
            {
                property.GetValueComparer(),
                property.GetKeyValueComparer(),
                property.GetProviderValueComparer(),
                mapping?.Comparer,
                mapping?.KeyComparer,
                mapping?.ProviderValueComparer,
            }.OfType<ValueComparer>())
        {
            ValidateCapture(comparer.EqualsExpression);
            ValidateCapture(comparer.HashCodeExpression);
            ValidateCapture(comparer.SnapshotExpression);
        }
    }

    internal static void ValidateSelectedConverter(
        ValueConverter converter
    )
    {
        ValidateCapture(converter.ConvertToProviderExpression);
        ValidateCapture(converter.ConvertFromProviderExpression);
    }

    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    private static void ValidateCapturedValue(
        object? value,
        HashSet<object> visited
    )
    {
        // WHY: Legal capture graphs can be deep or cyclic. A worklist keeps their depth off the call
        // stack while reference identity avoids invoking Host equality and hash-code callbacks.
        var pending = new Stack<(object? Value, IEnumerator? Elements)>();
        pending.Push((value, null));

        while (pending.TryPop(out var entry))
        {
            if (entry.Elements is { } elements)
            {
                if (elements.MoveNext())
                {
                    pending.Push(entry);
                    pending.Push((elements.Current, null));
                }

                continue;
            }

            value = entry.Value;

            if (value is null)
            {
                continue;
            }

            var runtimeType = value.GetType();

            if (IsLeafValue(value, runtimeType))
            {
                continue;
            }

            RequireNoContextCapture(value);

            if (!visited.Add(value))
            {
                continue;
            }

            if (value is Delegate callback)
            {
                foreach (var invocation in callback.GetInvocationList())
                {
                    pending.Push((invocation.Target, null));
                }

                continue;
            }

            if (value is Array array)
            {
                // WHY: A framework array enumerator preserves arbitrary rank/lower bounds while
                // retaining one position, rather than stacking every element of a wide capture.
                pending.Push((null, array.GetEnumerator()));

                continue;
            }

            PushManagedFields(pending, value, runtimeType);
        }
    }

    private static bool IsLeafValue(
        object value,
        Type runtimeType
    ) => value is string or Type
        || runtimeType.IsPrimitive
        || runtimeType.IsEnum
        || value is DateTime or DateTimeOffset or TimeSpan or decimal or Guid;

    private static void RequireNoContextCapture(
        object value
    )
    {
        if (value is DbContext
            or GraphAccess
            or IServiceProvider
            or ModelBuilder
            or IReadOnlyAnnotatable
            or IConventionModelBuilder
            or EntityTypeBuilder
            or PropertyBuilder
            or GraphDefinitionDeclaration
            or GraphSourceDeclaration
            or DbConnection
            or DbTransaction)
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.ContextCapture,
                "A graph binding cannot capture contexts, builders, model metadata, services, or connections.");
        }
    }

    // WHY: Captured field values carry arbitrary CLR types; reflection returns them as object.
    private static void PushManagedFields(
        Stack<(object? Value, IEnumerator? Elements)> pending,
        object value,
        Type runtimeType
    )
    {
        // WHY: Read managed fields only. Host getters would execute user code, and reflecting a
        // pointer field creates a fresh Pointer wrapper whose own pointer field repeats forever.
        // Unmanaged pointers cannot contain a managed reference; boxed structs still require traversal.
        for (var type = runtimeType; type is not null; type = type.BaseType)
        {
            foreach (var field in type.GetFields(
                BindingFlags.Instance
                | BindingFlags.Public
                | BindingFlags.NonPublic
                | BindingFlags.DeclaredOnly))
            {
                if (field.FieldType.IsPointer
                    || field.FieldType.IsFunctionPointer)
                {
                    continue;
                }

                pending.Push((field.GetValue(value), null));
            }
        }
    }

    private sealed class CaptureVisitor : ExpressionVisitor
    {
        protected override Expression VisitConstant(
            ConstantExpression node
        )
        {
            ValidateCapturedValue(node.Value, new HashSet<object>(ReferenceEqualityComparer.Instance));

            return node;
        }
    }
}
