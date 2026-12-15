namespace Doka.EntityFrameworkCore.Graph;

// WHY: The physical locator contains the mapped CLR values of heterogeneous EF properties.
internal sealed partial class GraphRelationalDbMutationStore
{
    /// <summary>Folds locators sharing all but one immutable coordinate into one parameterized set.</summary>
    private static Expression? LocatorSet(
        ParameterExpression row,
        IReadOnlyList<IReadOnlyDictionary<IProperty, object?>> locators,
        int start,
        int count
    )
    {
        if (count < 2)
        {
            return null;
        }

        // WHY: Do not create a Cartesian product of independent IN lists. Only one varying property is safe.
        // Leave converted or mutable values to the original per-locator predicate with its exact EF mapping.
        var first = locators[start];
        IProperty? varying = null;

        foreach (var (property, value) in first)
        {
            if (value is not (string or long or int or Guid)
                || property.GetRelationalTypeMapping()
                    .Converter is not null
                || property.ClrType != value.GetType())
            {
                return null;
            }

            for (var index = start + 1; index < start + count; index++)
            {
                var other = locators[index];

                if (other.Count != first.Count
                    || !other.TryGetValue(property, out var item)
                    || item?.GetType() != property.ClrType)
                {
                    return null;
                }

                if (!Equals(value, item))
                {
                    if (varying is not null
                        && !ReferenceEquals(property, varying))
                    {
                        return null;
                    }

                    varying = property;
                }
            }
        }

        if (varying is null)
        {
            return null;
        }

        var values = Array.CreateInstance(varying.ClrType, count);

        for (var index = 0; index < count; index++)
        {
            values.SetValue(locators[start + index][varying], index);
        }

        var membership = Expression.Call(
            typeof(Enumerable),
            nameof(Enumerable.Contains),
            [varying.ClrType],
            GraphRelationalProjection.Parameter(values, values.GetType()),
            GraphRelationalProjection.Property(row, varying));

        if (first.Count == 1)
        {
            return membership;
        }

        var shared = new Dictionary<IProperty, object?>(first);
        shared.Remove(varying);

        return Expression.AndAlso(Claims(row, shared), membership);
    }

    /// <summary>Indexes only the ordered locator cells of a projected row using the same EF key equality.</summary>
    private sealed class LocatorComparer : IEqualityComparer<IReadOnlyDictionary<IProperty, object?>>
    {
        private readonly IReadOnlyList<IProperty> _properties;

        internal LocatorComparer(
            IReadOnlyList<IProperty> properties
        )
        {
            _properties = properties;
        }

        /// <inheritdoc />
        public bool Equals(
            IReadOnlyDictionary<IProperty, object?>? left,
            IReadOnlyDictionary<IProperty, object?>? right
        ) => left is null || right is null
            ? ReferenceEquals(left, right)
            : Same(_properties, left, right);

        /// <inheritdoc />
        public int GetHashCode(
            IReadOnlyDictionary<IProperty, object?> locator
        )
        {
            var hash = new HashCode();

            // WHY: Hash in key order even when the detached row also includes unrelated payload cells.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _properties.Count; index++)
            {
                var property = _properties[index];
                var value = locator[property];
                hash.Add(
                    value is null
                        ? 0
                        : property
                            .GetKeyValueComparer()
                            .GetHashCode(value));
            }

            return hash.ToHashCode();
        }
    }
}
