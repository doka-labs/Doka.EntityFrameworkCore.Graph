namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Carries one complete node or edge key.</summary>
internal abstract class GraphSourceKey : GraphKeyValue
{
    private static readonly ConditionalWeakTable<Type, Func<object, GraphSourceKey>> s_factories = new();

    private protected GraphSourceKey() { }

    /// <summary>Creates the carrier for one typed node or edge key.</summary>
    internal static GraphSourceKey<TKey> Of<TKey>(
        TKey value
    )
        where TKey : notnull => new(value);

    /// <summary>Creates the carrier for a node or edge key that EF Core supplies as a tracked or read value.</summary>
    /// <remarks>
    /// Native reads and host saves resolve keys from mapped column values, which EF Core exposes as
    /// <see cref="object" />, so the key type is checked once here.
    /// </remarks>
    internal static GraphSourceKey FromTracked(
        Type keyType,
        object value
    )
    {
        RequireType(keyType, value);

        return s_factories
            .GetValue(keyType, static type => CreateFactory<GraphSourceKey>(typeof(GraphSourceKey<>), type))
            .Invoke(value);
    }

    // WHY: This overload is never called; it exists so the compiler rejects passing a carrier where a tracked value
    // is expected, which would otherwise nest carriers.
    /// <summary>Rejects at compile time a value that is already carried, which would otherwise nest carriers.</summary>
    [UsedImplicitly]
    [Obsolete("The value is already a key carrier; pass it on directly.", error: true)]
    internal static GraphSourceKey FromTracked(
        Type keyType,
        GraphKeyValue value
    ) => throw new InvalidOperationException("A key carrier cannot carry another key carrier.");
}
