namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Carries one complete graph-instance key.</summary>
internal abstract class GraphInstanceKey : GraphKeyValue
{
    private static readonly ConditionalWeakTable<Type, Func<object, GraphInstanceKey>> s_factories = new();

    private protected GraphInstanceKey() { }

    /// <summary>Creates the carrier for one typed graph-instance key.</summary>
    internal static GraphInstanceKey<TGraphKey> Of<TGraphKey>(
        TGraphKey value
    )
        where TGraphKey : notnull => new(value);

    /// <summary>Creates the carrier for a graph-instance key that EF Core supplies as a tracked or composed value.</summary>
    /// <remarks>
    /// Host saves discover graph instances from tracked entries and compose their keys from mapped column values;
    /// EF Core exposes those values as <see cref="object" />, so the key type is checked once here.
    /// </remarks>
    internal static GraphInstanceKey FromTracked(
        Type graphKeyType,
        object value
    )
    {
        RequireType(graphKeyType, value);

        return s_factories
            .GetValue(
                graphKeyType,
                static type => CreateFactory<GraphInstanceKey>(typeof(GraphInstanceKey<>), type))
            .Invoke(value);
    }

    // WHY: This overload is never called; it exists so the compiler rejects passing a carrier where a tracked value
    // is expected, which would otherwise nest carriers.
    /// <summary>Rejects at compile time a value that is already carried, which would otherwise nest carriers.</summary>
    [UsedImplicitly]
    [Obsolete("The value is already a key carrier; pass it on directly.", error: true)]
    internal static GraphInstanceKey FromTracked(
        Type keyType,
        GraphKeyValue value
    ) => throw new InvalidOperationException("A key carrier cannot carry another key carrier.");

    /// <summary>Returns the typed key when the carrier holds the requested graph-key type.</summary>
    internal TGraphKey Require<TGraphKey>()
        where TGraphKey : notnull => this is GraphInstanceKey<TGraphKey> typed
        ? typed.Value
        : throw new InvalidOperationException("The native operation carries another graph-key type.");
}
