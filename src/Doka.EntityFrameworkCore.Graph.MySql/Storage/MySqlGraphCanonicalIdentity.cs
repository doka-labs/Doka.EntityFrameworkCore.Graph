namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Owns native mapped/literal tuple equality for already qualified canonical component layouts.</summary>
internal static class MySqlGraphCanonicalIdentity
{
    private static readonly ConditionalWeakTable<Type, SimpleFactory> s_simpleFactories = new();

    /// <summary>Compares every declared coordinate of two complete direct canonical row tuples.</summary>
    internal static Expression Equal(
        GraphKeyDescriptor first,
        Expression left,
        GraphKeyDescriptor second,
        Expression right
    )
    {
        Expression match = Expression.Constant(true);

        for (var index = 0; index < first.Components.Count; index++)
        {
            match = Expression.AndAlso(
                match,
                Equal(first.Components[index], left, second.Components[index], right));
        }

        return match;
    }

    /// <summary>Compares one mapped or declared-literal coordinate without constructing a CLR key.</summary>
    internal static Expression Equal(
        GraphKeyComponentDescriptor first,
        Expression left,
        GraphKeyComponentDescriptor second,
        Expression right
    )
    {
        var firstValue = MySqlGraphProjection.Component(first, left);
        var secondValue = MySqlGraphProjection.Component(second, right);

        // WHY: Source scopes and endpoint/owner families share one literal evaluation boundary;
        // mapped row operands retain their ordinary native property comparison.
        return first.Literal is not null && second.Literal is not null
            ? MySqlGraphProjection.EqualLiterals(firstValue, secondValue)
            : MySqlGraphProjection.Equal(firstValue, secondValue);
    }

    /// <summary>Gets the actual ordinary identity of a parent, or null for a structural simple edge.</summary>
    internal static GraphKeyDescriptor? ParentKey(
        GraphSourceDescriptor source
    ) => source.Kind switch
    {
        GraphSourceKind.Recurrence => source.Roles.Single(role =>
                    role.Kind is GraphRoleKind.RecurrenceRuleKey)
                .KeyBinding
            ?? throw Unqualified("A recurrence owner has no complete declared rule identity."),
        GraphSourceKind.Instance => source.GraphKey,
        _ => source.Key,
    };

    /// <summary>Matches a feature's complete mapped owner reference against the actual parent row.</summary>
    internal static Expression FeatureOwner(
        GraphModelDescriptor descriptor,
        GraphSourceDescriptor owner,
        Expression ownerRow,
        GraphRoleDescriptor ownerRole,
        Expression featureRow,
        Func<GraphSourceDescriptor, IQueryable> currentRoot
    ) => FeatureOwnerCore(
        descriptor,
        owner,
        ownerRow,
        ownerRole,
        featureRow,
        key => MySqlGraphOriginalIdentity.FeatureOwner(descriptor, owner, ownerRow, key, featureRow, currentRoot));

    /// <summary>Matches the same owner tuple using actual observed canonical principal relations.</summary>
    internal static Expression FeatureOwnerObserved(
        GraphModelDescriptor descriptor,
        GraphSourceDescriptor owner,
        Expression ownerRow,
        GraphRoleDescriptor ownerRole,
        Expression featureRow,
        Func<GraphSourceDescriptor, GraphKeyDescriptor, MySqlGraphObservedRelation> observed
    ) => FeatureOwnerCore(
        descriptor,
        owner,
        ownerRow,
        ownerRole,
        featureRow,
        key => MySqlGraphOriginalIdentity.FeatureOwnerObserved(
            descriptor,
            owner,
            ownerRow,
            key,
            featureRow,
            observed));

    private static Expression FeatureOwnerCore(
        GraphModelDescriptor descriptor,
        GraphSourceDescriptor owner,
        Expression ownerRow,
        GraphRoleDescriptor ownerRole,
        Expression featureRow,
        Func<GraphKeyDescriptor, Expression> simple
    )
    {
        var key = RequireOwner(owner, ownerRole);

        if (owner.Kind is GraphSourceKind.Edge
            && !descriptor.IsMultigraph)
        {
            return simple(key);
        }

        var identity = ParentKey(owner)
            ?? throw Unqualified("A feature parent has no complete canonical identity.");

        if (identity.Components.Count != key.Components.Count)
        {
            throw Unqualified("A feature owner reference differs from its complete parent coordinate layout.");
        }

        Expression match = Expression.Constant(true);

        // WHY: FeatureOwnerCore folds identity.Components operands into the native expression tree in their current
        // order.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var index = 0; index < identity.Components.Count; index++)
        {
            var component = identity.Components[index];
            match = Expression.AndAlso(
                match,
                Equal(component, ownerRow, Component(key, component.Path), featureRow));
        }

        return match;
    }

    /// <summary>Matches a typed projected owner value without decoding a converted key in SQL.</summary>
    internal static Expression FeatureOwnerValue(
        GraphModelDescriptor descriptor,
        GraphSourceDescriptor owner,
        Expression ownerRow,
        GraphRoleDescriptor ownerRole,
        object typedOwnerModel,
        Func<GraphSourceDescriptor, IQueryable> currentRoot
    )
    {
        var key = RequireOwner(owner, ownerRole);

        if (!key.CanonicalType.IsInstanceOfType(typedOwnerModel))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "The typed owner value differs from its actual complete canonical declaration.");
        }

        if (owner.Kind is GraphSourceKind.Edge
            && !descriptor.IsMultigraph)
        {
            return MySqlGraphOriginalIdentity.FeatureOwnerValue(
                descriptor,
                owner,
                ownerRow,
                ReadSimpleKey(typedOwnerModel),
                currentRoot);
        }

        var identity = ParentKey(owner)
            ?? throw Unqualified("A feature parent has no complete canonical identity.");

        var values = MySqlGraphProjection.Split(key, typedOwnerModel);
        var ordered = new object?[identity.Components.Count];

        if (ordered.Length != values.Length)
        {
            throw Unqualified("A typed owner value differs from its complete parent coordinate layout.");
        }

        for (var index = 0; index < ordered.Length; index++)
        {
            ordered[index] = values[Component(key, identity.Components[index].Path)
                .Index];
        }

        return MySqlGraphProjection.EqualComponents(identity, ownerRow, ordered);
    }

    /// <summary>Finds one actual canonical path, optionally nested under a simple-edge endpoint.</summary>
    internal static GraphKeyComponentDescriptor Component(
        GraphKeyDescriptor key,
        IReadOnlyList<string> path,
        string? prefix = null
    )
    {
        GraphKeyComponentDescriptor? found = null;

        // WHY: Component checks key.Components in stored order and stops at the first invalid coordinate.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < key.Components.Count; index++)
        {
            var candidate = key.Components[index];
            var offset = prefix is null
                ? 0
                : 1;

            if (candidate.Path.Count != path.Count + offset
                || (prefix is not null && candidate.Path[0] != prefix))
            {
                continue;
            }

            var matches = true;

            for (var part = 0; part < path.Count; part++)
            {
                matches &= candidate.Path[part + offset] == path[part];
            }

            if (matches)
            {
                if (found is not null)
                {
                    throw Unqualified("A canonical owner path has multiple actual native coordinates.");
                }

                found = candidate;
            }
        }

        return found ?? throw Unqualified("A canonical owner path has no complete native coordinate.");
    }

    /// <summary>
    /// Invokes the existing typed Core simple-key constructor without another codec or equality rule.
    /// </summary>
    internal static object CreateSimpleKey(
        Type key,
        object first,
        object second,
        EdgeKind kind
    ) => Factory(key)
        .Create(first, second, kind);

    /// <summary>Reads only the known immutable Core key fields after its existing validity check.</summary>
    internal static SimpleParts ReadSimpleKey(
        object value
    ) => Factory(value.GetType())
        .Read(value);

    private static GraphKeyDescriptor RequireOwner(
        GraphSourceDescriptor owner,
        GraphRoleDescriptor role
    )
    {
        if (!StringComparer.Ordinal.Equals(role.RelatedSource, owner.Path)
            || role.KeyBinding is not { } key)
        {
            throw Unqualified("A feature reference requires its one actual declared parent and complete key.");
        }

        return key;
    }

    private static SimpleFactory Factory(
        Type key
    )
    {
        if (!key.IsGenericType
            || key.GetGenericTypeDefinition() != typeof(SimpleEdgeKey<>))
        {
            throw Unqualified("A typed structural owner must use the existing Core simple-edge key.");
        }

        return s_simpleFactories.GetValue(key, static type => new SimpleFactory(type));
    }

    private static GraphQueryException Unqualified(
        string message
    ) => new(GraphQueryFailureReason.QualificationUndetermined, message);

    /// <summary>Retains typed complete endpoint inputs, never an identity hash or serialized representation.</summary>
    /// <param name="First">The supplied first endpoint.</param>
    /// <param name="Second">The supplied second endpoint.</param>
    /// <param name="Kind">The actual structural direction.</param>
    internal readonly record struct SimpleParts(
        object First,
        object Second,
        EdgeKind Kind
    );

    private sealed class SimpleFactory
    {
        internal SimpleFactory(
            Type key
        )
        {
            var node = key
                .GetGenericArguments()[0];

            var authority = typeof(MySqlGraphSimpleEdgeIdentity<,>).MakeGenericType(node, key);
            var constructor = authority.GetProperty("Constructor", BindingFlags.Static | BindingFlags.NonPublic)
                ?? throw Unqualified("The existing typed simple-key constructor is unavailable.");

            var first = Expression.Parameter(typeof(object), "first");
            var second = Expression.Parameter(typeof(object), "second");
            var kind = Expression.Parameter(typeof(EdgeKind), "kind");
            var invoke = Expression.Invoke(
                Expression.Property(null, constructor),
                Expression.Convert(first, node),
                Expression.Convert(second, node),
                kind);

            Create = Expression
                .Lambda<Func<object, object, EdgeKind, object>>(
                    Expression.Convert(invoke, typeof(object)),
                    first,
                    second,
                    kind)
                .Compile();

            var value = Expression.Parameter(typeof(object), "value");
            var typed = Expression.Variable(key, "typed");
            var parts = typeof(SimpleParts).GetConstructor([typeof(object), typeof(object), typeof(EdgeKind)])
                ?? throw Unqualified("The structural owner parts constructor is unavailable.");

            var body = Expression.Block(
                [typed],
                Expression.Assign(typed, Expression.Convert(value, key)),
                Expression.Call(typed, nameof(SimpleEdgeKey<int>.EnsureValid), Type.EmptyTypes),
                Expression.New(
                    parts,
                    Expression.Convert(Expression.Property(typed, nameof(SimpleEdgeKey<int>.First)), typeof(object)),
                    Expression.Convert(
                        Expression.Property(typed, nameof(SimpleEdgeKey<int>.Second)),
                        typeof(object)),
                    Expression.Property(typed, nameof(SimpleEdgeKey<int>.Kind))));

            Read = Expression
                .Lambda<Func<object, SimpleParts>>(body, value)
                .Compile();
        }

        internal Func<object, object, EdgeKind, object> Create { get; }
        internal Func<object, SimpleParts> Read { get; }
    }
}
