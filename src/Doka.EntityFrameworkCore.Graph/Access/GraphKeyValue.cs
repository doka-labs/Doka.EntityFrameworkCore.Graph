namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Carries one complete canonical key through the provider-neutral native engine.</summary>
/// <remarks>
/// The engine serves every configured key type through shared stores, dialects and host views, so the carrier
/// keeps the key typed and confines the untyped column values to the EF Core parameter boundary.
/// </remarks>
internal abstract class GraphKeyValue
{
    private protected GraphKeyValue() { }

    /// <summary>Gets the key for EF Core and ADO.NET members that accept values only as object.</summary>
    /// <remarks>
    /// Parameter binding, value comparers and canonical coordinate binding receive mapped values as object;
    /// only those boundaries read this member.
    /// </remarks>
    internal abstract object UntypedValue { get; }

    /// <summary>Splits the key into the mapped column values of the given key descriptor.</summary>
    internal abstract object?[] Split(
        GraphKeyDescriptor key
    );

    /// <summary>Creates the carrier for one key of a source that EF Core supplies as a tracked or read value.</summary>
    /// <remarks>The source's graph key yields a graph-instance carrier; every other key yields a source carrier.</remarks>
    internal static GraphKeyValue FromTracked(
        GraphSourceDescriptor source,
        GraphKeyDescriptor key,
        object value
    ) => ReferenceEquals(key, source.GraphKey)
        ? GraphInstanceKey.FromTracked(key.CanonicalType, value)
        : GraphSourceKey.FromTracked(key.CanonicalType, value);

    /// <summary>Compiles one constructor delegate per configured key type for keys that EF Core supplies.</summary>
    private protected static Func<object, TCarrier> CreateFactory<TCarrier>(
        Type carrierDefinition,
        Type keyType
    )
    {
        var value = Expression.Parameter(typeof(object), "value");
        var carrier = carrierDefinition.MakeGenericType(keyType);
        var constructor = carrier.GetConstructor(
                BindingFlags.Instance | BindingFlags.NonPublic,
                [keyType])
            ?? throw new InvalidOperationException("The typed key carrier has no key constructor.");

        return Expression
            .Lambda<Func<object, TCarrier>>(
                Expression.New(constructor, Expression.Convert(value, keyType)),
                value)
            .Compile();
    }

    /// <summary>Checks a key that EF Core supplies as a tracked or composed value against its configured type.</summary>
    private protected static void RequireType(
        Type keyType,
        object value
    )
    {
        ArgumentNullException.ThrowIfNull(keyType);
        ArgumentNullException.ThrowIfNull(value);

        if (!keyType.IsInstanceOfType(value))
        {
            throw new InvalidOperationException("A tracked key does not match its configured key type.");
        }
    }
}
