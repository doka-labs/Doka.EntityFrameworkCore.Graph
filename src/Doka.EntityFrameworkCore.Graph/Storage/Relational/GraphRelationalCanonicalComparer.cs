namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Composes stored representatives and pure graph-instance comparison from the same components.</summary>
internal sealed class GraphRelationalCanonicalComparer<TKey> : IEqualityComparer<TKey>
    where TKey : notnull
{
    private static readonly ConditionalWeakTable<GraphKeyDescriptor,
        Lazy<GraphRelationalCanonicalComparer<TKey>>> s_cache = new();

    // WHY: Immutable constant data; each closed generic type holding its own copy shares no state.
    // ReSharper disable once StaticMemberInGenericType
    private static readonly GraphSupport s_unknown = new(
        GraphSupportStatus.Undetermined,
        [new GraphSupportRequirement("GraphInstanceComparisonRequired")]);

    // WHY: Immutable constant data; each closed generic type holding its own copy shares no state.
    // ReSharper disable once StaticMemberInGenericType
    private static readonly GraphSupport s_conflict = new(
        GraphSupportStatus.Unsupported,
        [new GraphSupportRequirement("GraphInstanceComparisonConflict")]);

    private readonly Func<TKey, TKey, bool> _equals;
    private readonly Func<TKey, int> _hash;
    private Lazy<(GraphModelDescriptor Owner, GraphReferenceComparison<TKey> Comparison)>? _reference;

    private GraphRelationalCanonicalComparer(
        GraphKeyDescriptor key
    )
    {
        (_equals, _hash) = Compose(key, false);
    }

    /// <summary>Uses the original exact comparer for stored, SQL-normalized canonical representatives.</summary>
    public bool Equals(
        TKey? x,
        TKey? y
    ) => x is null
        ? y is null
        : y is not null && _equals(x, y);

    /// <summary>Hashes the same complete provider values used by stored-representative equality.</summary>
    public int GetHashCode(
        TKey obj
    )
    {
        // WHY: Runtime comparer callers can supply null despite TKey's static notnull constraint.
        // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
        if (obj is null)
        {
            return 0;
        }

        return _hash(obj);
    }

    /// <summary>Reuses the original exact-provider representative comparer without per-lookup leaf arrays.</summary>
    internal static GraphRelationalCanonicalComparer<TKey> Get(
        GraphKeyDescriptor key
    ) => s_cache.GetValue(
            key,
            static descriptor => new Lazy<GraphRelationalCanonicalComparer<TKey>>(
                () => new GraphRelationalCanonicalComparer<TKey>(descriptor),
                LazyThreadSafetyMode.ExecutionAndPublication))
        .Value;

    /// <summary>Requires consistent declared comparisons throughout the complete qualified graph-key family.</summary>
    internal static GraphReferenceComparison<TKey> GetReferenceComparison(
        GraphModelDescriptor definition,
        GraphKeyDescriptor key
    )
    {
        var plan = Get(key);
        var reference = Volatile.Read(ref plan._reference);

        if (reference is null)
        {
            var candidate = new Lazy<(GraphModelDescriptor, GraphReferenceComparison<TKey>)>(
                () => (definition, plan.CreateReferenceComparison(definition, key)),
                LazyThreadSafetyMode.ExecutionAndPublication);

            reference = Interlocked.CompareExchange(ref plan._reference, candidate, null) ?? candidate;
        }

        var value = reference.Value;

        // WHY: The normal compiler gives every definition its own key descriptor. A caller of
        // this internal seam must still not reuse a family's proof for another definition.
        return ReferenceEquals(value.Owner, definition)
            ? value.Comparison
            : plan.CreateReferenceComparison(definition, key);
    }

    private GraphReferenceComparison<TKey> CreateReferenceComparison(
        GraphModelDescriptor definition,
        GraphKeyDescriptor key
    )
    {
        if (!TryFamilyDeclarations(definition, key, out var declarations, out var physicalTextKnown))
        {
            return new GraphReferenceComparison<TKey>(_equals, null, s_conflict);
        }

        if (!physicalTextKnown)
        {
            return new GraphReferenceComparison<TKey>(_equals, null, s_unknown);
        }

        for (var index = 0; index < key.Components.Count; index++)
        {
            var component = key.Components[index];
            var type = component.Converter?.ProviderClrType ?? component.ClrType;

            if (declarations?[index] is { } declaration
                && declaration.ProviderType != type)
            {
                return new GraphReferenceComparison<TKey>(_equals, null, s_conflict);
            }

            if (type == typeof(string)
                && declarations?[index] is null)
            {
                // WHY: Even a binary-named text collation can ignore padding. Exact equal
                // provider values remain sufficient, but arbitrary aliases need a declared contract.
                return new GraphReferenceComparison<TKey>(_equals, null, s_unknown);
            }
        }

        if (declarations is null)
        {
            // WHY: The ordinary nontext contract already has exact complete native equality;
            // reusing its delegates avoids another comparer and expression compilation per key.
            return new GraphReferenceComparison<TKey>(_equals, this, GraphSupport.Supported);
        }

        var full = Compose(key, true, declarations);

        return new GraphReferenceComparison<TKey>(
            _equals,
            new QualifiedComparer(full.Equal, full.Hash),
            GraphSupport.Supported);
    }

    /// <summary>Collects one consistent comparison declaration per component across the graph-key family.</summary>
    private static bool TryFamilyDeclarations(
        GraphModelDescriptor definition,
        GraphKeyDescriptor key,
        out GraphKeyComparisonDescriptor?[]? declarations,
        out bool physicalTextKnown
    )
    {
        declarations = null;
        physicalTextKnown = true;

        // WHY: Check candidate graph keys directly from the indexed source description.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < definition.Sources.Count; sourceIndex++)
        {
            if (definition.Sources[sourceIndex].GraphKey is not { } candidate)
            {
                continue;
            }

            if (candidate.Components.Count != key.Components.Count)
            {
                return false;
            }

            for (var index = 0; index < key.Components.Count; index++)
            {
                var component = candidate.Components[index];
                var providerType = component.Converter?.ProviderClrType ?? component.ClrType;
                var facts = component.Property?.NativeFacts;

                if (providerType == typeof(string)
                    && (facts is not { Count: > 0 }
                        || facts.Any(fact => string.IsNullOrWhiteSpace(fact.Collation))))
                {
                    // WHY: A Host equality assertion cannot identify an otherwise unknown physical
                    // text collation. Pure reference comparison must not open SQL to fill that gap.
                    physicalTextKnown = false;
                }

                var other = component.Comparison;

                if (other is null)
                {
                    continue;
                }

                declarations ??= new GraphKeyComparisonDescriptor?[key.Components.Count];
                var selected = declarations[index];

                if (selected is not null
                    && (selected.ProviderType != other.ProviderType
                        || !GraphKeyComparisonDescriptor.SameExpression(
                            selected.EqualsExpression,
                            other.EqualsExpression)
                        || !GraphKeyComparisonDescriptor.SameExpression(
                            selected.HashExpression,
                            other.HashExpression)))
                {
                    return false;
                }

                declarations[index] ??= other;
            }
        }

        return true;
    }

    private static (Func<TKey, TKey, bool> Equal, Func<TKey, int> Hash) Compose(
        GraphKeyDescriptor key,
        bool providerComparison,
        GraphKeyComparisonDescriptor?[]? declarations = null
    )
    {
        var first = Expression.Parameter(typeof(TKey), "first");
        var second = Expression.Parameter(typeof(TKey), "second");
        Expression equal = Expression.Constant(true);
        Expression hash = Expression.Constant(17);

        for (var index = 0; index < key.Components.Count; index++)
        {
            var component = key.Components[index];
            Expression left = first;
            Expression right = second;

            // WHY: Advance both expression paths together through the indexed member names.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var part = 0; part < component.Path.Count; part++)
            {
                left = Expression.PropertyOrField(left, component.Path[part]);
                right = Expression.PropertyOrField(right, component.Path[part]);
            }

            if (component.Converter is { } converter)
            {
                left = GraphRelationalProjection.Apply(converter.ConvertToProviderExpression, left);
                right = GraphRelationalProjection.Apply(converter.ConvertToProviderExpression, right);
            }

            var (atomEqual, atomHash) = Atom(component, left, right, providerComparison, declarations?[index]);

            if (!left.Type.IsValueType)
            {
                atomHash = Expression.Condition(
                    Expression.Equal(left, Expression.Constant(null, left.Type)),
                    Expression.Constant(0),
                    atomHash);
            }

            equal = Expression.AndAlso(equal, atomEqual);
            hash = Expression.Add(Expression.Multiply(hash, Expression.Constant(31)), atomHash);
        }

        return (Expression
                .Lambda<Func<TKey, TKey, bool>>(equal, first, second)
                .Compile(),
            Expression
                .Lambda<Func<TKey, int>>(hash, first)
                .Compile());
    }

    /// <summary>Selects the declared, provider or default equality and hash of one key component.</summary>
    private static (Expression Equal, Expression Hash) Atom(
        GraphKeyComponentDescriptor component,
        Expression left,
        Expression right,
        bool providerComparison,
        GraphKeyComparisonDescriptor? declaration
    )
    {
        if (providerComparison && declaration is { } family)
        {
            // WHY: The preferred physical source may have no declaration. The one family
            // pass selects a consistent actual EF declaration, not untrusted stored callbacks.
            var origin = family.Declaration.Metadata;
            GraphModelValidator.ValidateSelectedMapping(origin);
            var comparer = family.ResolveComparer(origin);

            if (comparer.Type != left.Type)
            {
                throw new GraphMappingException("The family comparer does not accept its converted key values.");
            }

            return (comparer.ExtractEqualsBody(left, right), comparer.ExtractHashCodeBody(left));
        }

        if (providerComparison && component.Property is { } mapped)
        {
            GraphModelValidator.ValidateSelectedMapping(mapped.Metadata);
            var comparer = mapped.Metadata.GetProviderValueComparer();

            if (comparer.Type != left.Type)
            {
                throw new GraphMappingException("The provider comparer does not accept its converted key values.");
            }

            return (comparer.ExtractEqualsBody(left, right), comparer.ExtractHashCodeBody(left));
        }

        if (left.Type == typeof(byte[]))
        {
            var comparer = Expression.Constant(
                StructuralComparisons.StructuralEqualityComparer,
                typeof(IEqualityComparer));

            return (
                Expression.Call(
                    comparer,
                    nameof(IEqualityComparer.Equals),
                    null,
                    left,
                    right),
                Expression.Call(
                    comparer,
                    nameof(IEqualityComparer.GetHashCode),
                    null,
                    left));
        }

        var comparerType = typeof(EqualityComparer<>).MakeGenericType(left.Type);
        var defaultComparer = Expression.Property(null, comparerType.GetProperty("Default")!);

        return (
            Expression.Call(
                defaultComparer,
                comparerType.GetMethod("Equals", [left.Type, left.Type])!,
                left,
                right),
            Expression.Call(defaultComparer, comparerType.GetMethod("GetHashCode", [left.Type])!, left));
    }

    /// <summary>Exposes full equality and hashing only for an entirely qualified native profile.</summary>
    private sealed class QualifiedComparer : IEqualityComparer<TKey>
    {
        private readonly Func<TKey, TKey, bool> _equal;
        private readonly Func<TKey, int> _hash;

        public QualifiedComparer(
            Func<TKey, TKey, bool> equal,
            Func<TKey, int> hash
        )
        {
            _equal = equal;
            _hash = hash;
        }

        public bool Equals(
            TKey? x,
            TKey? y
        ) => x is null
            ? y is null
            : y is not null && _equal(x, y);

        public int GetHashCode(
            TKey obj
        )
        {
            // WHY: Runtime comparer callers can supply null despite TKey's static notnull constraint.
            // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
            if (obj is null)
            {
                return 0;
            }

            return _hash(obj);
        }
    }
}
