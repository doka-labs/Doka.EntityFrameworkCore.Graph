namespace Doka.EntityFrameworkCore.Graph;

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>
/// Composes ordinary EF expressions; it never translates expressions to SQL or evaluates row predicates.
/// </summary>
internal static partial class GraphRelationalProjection
{
    private static readonly ConditionalWeakTable<GraphKeyDescriptor, KeyParts> s_parts = new();
    private static readonly ConditionalWeakTable<Type, Func<object?, Expression>> s_parameterFactories = new();
    private static readonly ConditionalWeakTable<Type, MethodInfo> s_properties = new();

    // WHY: Name-based Expression.Call scans EF's overloads per column. Cache only the method,
    // never an expression that could retain a row, query provider or context.
    private static readonly MethodInfo s_propertyMethod =
        ((MethodCallExpression)((Expression<Func<object, int>>)(row => EF.Property<int>(row, "Key"))).Body).Method
        .GetGenericMethodDefinition();

    private static readonly MethodInfo s_captureMethod = typeof(GraphRelationalProjection).GetMethod(
        nameof(Capture),
        BindingFlags.Static | BindingFlags.NonPublic)!;

    private static readonly MethodInfo s_parameterMarker =
        ((MethodCallExpression)((Expression<Func<int, int>>)(value => EF.Parameter(value))).Body).Method
        .GetGenericMethodDefinition();

    /// <summary>Binds one operation-local value through the same captured-member shape as ordinary EF LINQ.</summary>
    internal static Expression Parameter(
        object? value,
        Type mappedType
    )
    {
        var factory = s_parameterFactories.GetValue(
            mappedType,
            static type => s_captureMethod
                .MakeGenericMethod(type)
                .CreateDelegate<Func<object?, Expression>>());

        return factory(value);
    }

    internal static Expression Property(
        Expression row,
        IProperty property
    ) => Expression.Call(
        s_properties.GetValue(property.ClrType, static type => s_propertyMethod.MakeGenericMethod(type)),
        row,
        Expression.Constant(property.Name));

    internal static Expression Property(
        Expression row,
        GraphPropertyDescriptor property
    ) => Property(row, property.Metadata);

    internal static Expression Replace(
        Expression expression,
        Expression source,
        Expression target
    ) => new Substitution(source, target).Visit(expression)!;

    internal static Expression Apply(
        LambdaExpression expression,
        Expression argument
    ) => Replace(expression.Body, expression.Parameters[0], argument);

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
