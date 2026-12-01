namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphRelationalProjection
{
    internal static Expression ReadKey(
        GraphKeyDescriptor key,
        Expression row
    ) => key.Read is { } read
        ? Apply(read, row)
        : throw new GraphQueryException(
            GraphQueryFailureReason.UnsupportedCombination,
            "The mapped canonical key has no qualified scalar/component read expression.");

    internal static object?[] Split(
        GraphKeyDescriptor key,
        object value
    ) => s_parts
        .GetValue(key, static descriptor => new KeyParts(descriptor))
        .ToParts(value);

    /// <summary>Splits a carried key into the mapped column values of its descriptor.</summary>
    /// <remarks>
    /// Overload resolution prefers these forms for carriers, so a carrier never reaches the typed form as TKey.
    /// </remarks>
    internal static object?[] Split(
        GraphKeyDescriptor key,
        GraphKeyValue value
    ) => value.Split(key);

    /// <summary>Splits a carried graph-instance key into the mapped column values of its descriptor.</summary>
    internal static object?[] Split(
        GraphKeyDescriptor key,
        GraphInstanceKey value
    ) => value.Split(key);

    /// <summary>Splits a carried node or edge key into the mapped column values of its descriptor.</summary>
    internal static object?[] Split(
        GraphKeyDescriptor key,
        GraphSourceKey value
    ) => value.Split(key);

    /// <summary>Splits one typed key into the mapped column values of its descriptor.</summary>
    internal static object?[] Split<TKey>(
        GraphKeyDescriptor key,
        TKey value
    ) => TypedKeyParts<TKey>
        .Cache
        .GetValue(key, static descriptor => TypedKeyParts<TKey>.Compile(descriptor))
        .Invoke(value);

    /// <summary>Snapshots complete mapped coordinates and invokes their sole canonical key constructor.</summary>
    internal static object Compose(
        GraphKeyDescriptor key,
        IReadOnlyList<object?> values
    )
    {
        var components = SnapshotComponents(key, values);

        return key.Compose is null
            ? components[0]
            ?? throw Invariant("A required scalar canonical key cannot be null.")
            : KeyComposer
                .Cache
                .GetValue(key, static shape => new KeyComposer(shape))
                .FromParts(components);
    }

    /// <summary>Snapshots complete mapped coordinates and composes the key as its configured key type.</summary>
    internal static TKey Compose<TKey>(
        GraphKeyDescriptor key,
        IReadOnlyList<object?> values
    )
    {
        var components = SnapshotComponents(key, values);

        if (key.Compose is not null)
        {
            return TypedKeyComposer<TKey>
                .Cache
                .GetValue(key, static shape => TypedKeyComposer<TKey>.Compile(shape))
                .Invoke(components);
        }

        return components[0] is TKey scalar
            ? scalar
            : throw Invariant("A required scalar canonical key is null or differs from its configured key type.");
    }

    private sealed class KeyParts
    {
        internal KeyParts(
            GraphKeyDescriptor key
        )
        {
            var value = Expression.Parameter(typeof(object), "key");
            var typed = Expression.Convert(value, key.CanonicalType);
            var body = key.Split is { } split
                ? Apply(split, typed)
                : Expression.NewArrayInit(typeof(object), value);

            ToParts = Expression
                .Lambda<Func<object, object?[]>>(body, value)
                .Compile();
        }

        internal Func<object, object?[]> ToParts { get; }
    }

    private static class TypedKeyParts<TKey>
    {
        internal static readonly ConditionalWeakTable<GraphKeyDescriptor, Func<TKey, object?[]>> Cache = new();

        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        internal static Func<TKey, object?[]> Compile(
            GraphKeyDescriptor key
        )
        {
            if (!key.CanonicalType.IsAssignableFrom(typeof(TKey)))
            {
                throw Invariant("A typed key does not match its canonical key type.");
            }

            var value = Expression.Parameter(typeof(TKey), "key");
            Expression typed = typeof(TKey) == key.CanonicalType
                ? value
                : Expression.Convert(value, key.CanonicalType);

            var body = key.Split is { } split
                ? Apply(split, typed)
                : Expression.NewArrayInit(typeof(object), Expression.Convert(value, typeof(object)));

            return Expression
                .Lambda<Func<TKey, object?[]>>(body, value)
                .Compile();
        }
    }

    private static class TypedKeyComposer<TKey>
    {
        internal static readonly ConditionalWeakTable<GraphKeyDescriptor, Func<object?[], TKey>> Cache = new();

        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        internal static Func<object?[], TKey> Compile(
            GraphKeyDescriptor key
        )
        {
            var compose = key.Compose
                ?? throw Invariant("A composite canonical key has no qualified constructor.");

            if (!typeof(TKey).IsAssignableFrom(key.CanonicalType))
            {
                throw Invariant("A composed key does not match its configured key type.");
            }

            var values = Expression.Parameter(typeof(object[]), "components");
            var body = Apply(compose, values);

            return Expression
                .Lambda<Func<object?[], TKey>>(
                    body.Type == typeof(TKey)
                        ? body
                        : Expression.Convert(body, typeof(TKey)),
                    values)
                .Compile();
        }
    }

    private sealed class KeyComposer
    {
        // WHY: Composition owns its weak cache separately. Split-only read paths retain their
        // existing allocations and do not compile a canonical constructor they never consume.
        internal static readonly ConditionalWeakTable<GraphKeyDescriptor, KeyComposer> Cache = new();

        internal KeyComposer(
            GraphKeyDescriptor key
        )
        {
            var compose = key.Compose
                ?? throw Invariant("A composite canonical key has no qualified constructor.");

            var values = Expression.Parameter(typeof(object[]), "components");
            var body = Apply(compose, values);
            FromParts = Expression
                .Lambda<Func<object?[], object>>(Expression.Convert(body, typeof(object)), values)
                .Compile();
        }

        internal Func<object?[], object> FromParts { get; }
    }
}
