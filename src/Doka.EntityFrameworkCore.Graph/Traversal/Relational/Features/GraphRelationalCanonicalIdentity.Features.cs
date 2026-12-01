namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphRelationalCanonicalIdentity
{
    private static readonly ConditionalWeakTable<Type, SimpleFactory> s_simpleFactories = new();

    // WHY: Cache the existing pure simple-owner mechanism once; typed owner composition adds no per-call closure.
    private static readonly Func<
        GraphModelDescriptor,
        GraphSourceDescriptor,
        Expression,
        SimpleParts,
        Func<GraphSourceDescriptor, IQueryable>,
        Expression> s_simpleOwnerValue = GraphRelationalOriginalIdentity.FeatureOwnerValue;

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
        key => GraphRelationalOriginalIdentity.FeatureOwner(
            descriptor,
            owner,
            ownerRow,
            key,
            featureRow,
            currentRoot));

    /// <summary>Composes shared owner-key semantics while retaining the caller's simple-edge root mechanism.</summary>
    /// <param name="descriptor">The actual graph definition.</param>
    /// <param name="owner">The selected parent source.</param>
    /// <param name="ownerRow">The qualified parent row expression.</param>
    /// <param name="ownerRole">The feature's declared parent reference.</param>
    /// <param name="featureRow">The qualified feature row expression.</param>
    /// <param name="simple">The existing simple-edge mechanism, invoked immediately only for a simple parent.</param>
    /// <returns>The same left-associated canonical owner predicate or the selected simple-edge predicate.</returns>
    internal static Expression FeatureOwnerCore(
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

        // WHY: Build a left-associated owner predicate by canonical component index.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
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
        GraphSourceKey typedOwnerModel,
        Func<GraphSourceDescriptor, IQueryable> currentRoot
    ) => FeatureOwnerValueCore(
        descriptor,
        owner,
        ownerRow,
        ownerRole,
        typedOwnerModel,
        currentRoot,
        s_simpleOwnerValue);

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Validates and composes a typed owner through the caller's existing simple-owner mechanism.</summary>
    /// <param name="descriptor">The actual graph definition.</param>
    /// <param name="owner">The selected parent source.</param>
    /// <param name="ownerRow">The qualified parent row expression.</param>
    /// <param name="ownerRole">The feature's declared parent reference.</param>
    /// <param name="typedOwnerModel">The actual complete typed parent value.</param>
    /// <param name="currentRoot">The existing qualified original-row supplier.</param>
    /// <param name="simple">A cached noncapturing simple-owner mechanism, invoked only for a simple parent.</param>
    /// <returns>The native predicate for the validated complete parent value.</returns>
    internal static Expression FeatureOwnerValueCore(
        GraphModelDescriptor descriptor,
        GraphSourceDescriptor owner,
        Expression ownerRow,
        GraphRoleDescriptor ownerRole,
        GraphSourceKey typedOwnerModel,
        Func<GraphSourceDescriptor, IQueryable> currentRoot,
        Func<GraphModelDescriptor, GraphSourceDescriptor, Expression, SimpleParts,
            Func<GraphSourceDescriptor, IQueryable>, Expression> simple
    )
    {
        var key = RequireOwner(owner, ownerRole);

        if (!key.CanonicalType.IsInstanceOfType(typedOwnerModel.UntypedValue))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "The typed owner value differs from its actual complete canonical declaration.");
        }

        if (owner.Kind is GraphSourceKind.Edge
            && !descriptor.IsMultigraph)
        {
            return simple(
                descriptor,
                owner,
                ownerRow,
                ReadSimpleKey(typedOwnerModel),
                currentRoot);
        }

        var identity = ParentKey(owner)
            ?? throw Unqualified("A feature parent has no complete canonical identity.");

        var values = typedOwnerModel.Split(key);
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

        return GraphRelationalProjection.EqualComponents(identity, ownerRow, ordered);
    }

    /// <summary>Finds one actual canonical path, optionally nested under a simple-edge endpoint.</summary>
    internal static GraphKeyComponentDescriptor Component(
        GraphKeyDescriptor key,
        IReadOnlyList<string> path,
        string? prefix = null
    )
    {
        GraphKeyComponentDescriptor? found = null;

        // WHY: Keep ordered index access to resolve the first canonical component matching the requested path.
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
    internal static GraphSourceKey CreateSimpleKey(
        Type key,
        GraphSourceKey first,
        GraphSourceKey second,
        EdgeKind kind
    ) => Factory(key)
        .Create(first, second, kind);

    // WHY: Native readers compose endpoint keys from column values that EF Core and ADO.NET expose as object.
    /// <summary>Creates a simple edge key from endpoint values that native reads supply as mapped values.</summary>
    /// <remarks>
    /// Native readers compose endpoint keys from column values that EF Core and ADO.NET expose as object; the
    /// endpoints are checked against the configured node-key type before the typed factory runs.
    /// </remarks>
    internal static GraphSourceKey CreateSimpleKey(
        Type key,
        object first,
        object second,
        EdgeKind kind
    )
    {
        var node = key
            .GetGenericArguments()[0];

        return CreateSimpleKey(
            key,
            GraphSourceKey.FromTracked(node, first),
            GraphSourceKey.FromTracked(node, second),
            kind);
    }

    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    /// <summary>Reads a simple edge key that native reads supply as a mapped value.</summary>
    internal static SimpleParts ReadSimpleKey(
        Type key,
        object value
    ) => ReadSimpleKey(GraphSourceKey.FromTracked(key, value));

    /// <summary>Reads only the known immutable Core key fields after its existing validity check.</summary>
    internal static SimpleParts ReadSimpleKey(
        GraphSourceKey value
    ) => Factory(value.UntypedValue.GetType())
        .Read(value);

    /// <summary>Requires a feature reference to select its actual parent and complete canonical key.</summary>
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
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    internal readonly record struct SimpleParts(
        GraphSourceKey First,
        GraphSourceKey Second,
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

            var authority = typeof(GraphRelationalSimpleEdgeIdentity<,>).MakeGenericType(node, key);
            var constructor = authority.GetProperty("Constructor", BindingFlags.Static | BindingFlags.NonPublic)
                ?? throw Unqualified("The existing typed simple-key constructor is unavailable.");

            var nodeCarrier = typeof(GraphSourceKey<>).MakeGenericType(node);
            var edgeCarrier = typeof(GraphSourceKey<>).MakeGenericType(key);
            var nodeValue = nodeCarrier.GetProperty(
                    nameof(GraphSourceKey<>.Value),
                    BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw Unqualified("The typed node key carrier has no value.");

            var edgeValue = edgeCarrier.GetProperty(
                    nameof(GraphSourceKey<>.Value),
                    BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw Unqualified("The typed edge key carrier has no value.");

            var nodeConstructor = nodeCarrier.GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, [node])
                ?? throw Unqualified("The typed node key carrier has no key constructor.");

            var edgeConstructor = edgeCarrier.GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, [key])
                ?? throw Unqualified("The typed edge key carrier has no key constructor.");

            var first = Expression.Parameter(typeof(GraphSourceKey), "first");
            var second = Expression.Parameter(typeof(GraphSourceKey), "second");
            var kind = Expression.Parameter(typeof(EdgeKind), "kind");
            var invoke = Expression.Invoke(
                Expression.Property(null, constructor),
                Expression.Property(Expression.Convert(first, nodeCarrier), nodeValue),
                Expression.Property(Expression.Convert(second, nodeCarrier), nodeValue),
                kind);

            Create = Expression
                .Lambda<Func<GraphSourceKey, GraphSourceKey, EdgeKind, GraphSourceKey>>(
                    Expression.New(edgeConstructor, invoke),
                    first,
                    second,
                    kind)
                .Compile();

            var value = Expression.Parameter(typeof(GraphSourceKey), "value");
            var typed = Expression.Variable(key, "typed");
            var parts = typeof(SimpleParts).GetConstructor(
                    [typeof(GraphSourceKey), typeof(GraphSourceKey), typeof(EdgeKind)])
                ?? throw Unqualified("The structural owner parts constructor is unavailable.");

            var body = Expression.Block(
                [typed],
                Expression.Assign(typed, Expression.Property(Expression.Convert(value, edgeCarrier), edgeValue)),
                Expression.Call(typed, nameof(SimpleEdgeKey<>.EnsureValid), Type.EmptyTypes),
                Expression.New(
                    parts,
                    Expression.New(nodeConstructor, Expression.Property(typed, nameof(SimpleEdgeKey<>.First))),
                    Expression.New(nodeConstructor, Expression.Property(typed, nameof(SimpleEdgeKey<>.Second))),
                    Expression.Property(typed, nameof(SimpleEdgeKey<>.Kind))));

            Read = Expression
                .Lambda<Func<GraphSourceKey, SimpleParts>>(body, value)
                .Compile();
        }

        internal Func<GraphSourceKey, GraphSourceKey, EdgeKind, GraphSourceKey> Create { get; }
        internal Func<GraphSourceKey, SimpleParts> Read { get; }
    }
}
