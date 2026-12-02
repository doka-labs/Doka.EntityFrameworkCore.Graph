namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>
/// Inspects source predicate and physical identity eligibility without acquiring execution authority.
/// </summary>
internal static partial class MySqlGraphWriterSourceQuery
{
    /// <summary>Shares strict eligibility without an actual protected source-read capability.</summary>
    internal static void ValidateShape(
        GraphSourceDescriptor source
    )
    {
        MySqlGraphPhysicalReadBasis.Validate(source.Metadata);
        ValidateRawPhysicalLocator(MySqlGraphSourceQuery.Locator(source));
        var predicates = InspectPredicates(source);

        if (!predicates.IsLocal)
        {
            throw Unsupported("Independent predicate dependencies require their actual coordinated Host protection.");
        }
    }

    /// <summary>Inspects declared coverage without granting a current read or native write permission.</summary>
    internal static GraphSupport InspectShape(
        GraphBinding binding,
        GraphSourceDescriptor source
    ) => InspectShape(binding, source, InspectPredicates(source));

    /// <summary>Inspects the unchanged Host-filter footprint for a separately issued canonical purpose.</summary>
    internal static GraphSupport InspectCanonicalShape(
        GraphBinding binding,
        GraphSourceDescriptor source
    )
    {
        var dependencies = MySqlGraphSourceDependencies.CollectHostSource(source);
        var predicates = new PredicateShape(source.Metadata) { Dependencies = dependencies };

        // WHY: Visit dependencies in captured order while collecting the actual query dependencies.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < dependencies.Count; index++)
        {
            for (var entity = dependencies[index]; entity is not null; entity = entity.BaseType)
            {
                foreach (var filter in entity.GetDeclaredQueryFilters())
                {
                    predicates.Visit(filter.Expression);
                }
            }
        }

        return InspectShape(binding, source, predicates);
    }

    private static GraphSupport InspectShape(
        GraphBinding binding,
        GraphSourceDescriptor source,
        PredicateShape predicates
    )
    {
        binding.Validate();
        MySqlGraphPhysicalReadBasis.Validate(source.Metadata);
        ValidateRawPhysicalLocator(MySqlGraphSourceQuery.Locator(source));

        if (binding.Descriptor.Sources.All(candidate => !ReferenceEquals(candidate, source)))
        {
            throw Unsupported("Source inquiry requires this actual bound graph definition.");
        }

        if (!predicates.IsStable)
        {
            throw Unsupported("A volatile SQL clock cannot be stabilized by declared Host writer protection.");
        }

        if (!predicates.OperationsQualified)
        {
            throw Unsupported("A source operation has no qualified complete dependency and stability basis.");
        }

        if (predicates.IsLocal)
        {
            return GraphSupport.Supported;
        }

        var proofs = binding
            .Descriptor
            .HostReadProofs
            .Where(proof =>
                proof.SourcePaths.Contains(source.Path, StringComparer.Ordinal)
                || ReferenceEquals(proof.OwnerSource, source))
            .ToArray();

        if (proofs.Length == 0)
        {
            throw Unsupported("The nonlocal source has no exact declared protection owner or source coverage.");
        }

        var entities = predicates.Dependencies;

        // WHY: InspectShape checks entities in stored order and stops at the first invalid coordinate.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var index = 0; index < entities.Count; index++)
        {
            var entity = entities[index];

            if (ReferenceEquals(entity, source.Metadata))
            {
                continue;
            }

            var covered = proofs.Any(proof => ReferenceEquals(proof.OwnerSource?.Metadata, entity)
                || proof.Dependencies.Any(dependency => ReferenceEquals(dependency.Metadata, entity))
                || proof.SourcePaths.Any(path => binding.Descriptor.Sources.Any(candidate =>
                    candidate.Path == path && ReferenceEquals(candidate.Metadata, entity))));

            if (!covered)
            {
                throw Unsupported("A consumed source root is absent from the complete declared protection union.");
            }
        }

        // WHY: Metadata establishes declarations only. The actual guard still owns native
        // ranges, captured B/P, domain identity and sealed before-participation observations.
        return new GraphSupport(
            GraphSupportStatus.Conditional,
            [new GraphSupportRequirement("ActualProtectedSourceReadRequired")]);
    }

    private static PredicateShape InspectPredicates(
        GraphSourceDescriptor source
    )
    {
        var predicates = new PredicateShape(source.Metadata);

        for (var entity = source.Metadata; entity is not null; entity = entity.BaseType)
        {
            foreach (var filter in entity.GetDeclaredQueryFilters())
            {
                predicates.Visit(filter.Expression);
            }
        }

        // WHY: Visit source.Roles in captured order while collecting the actual query dependencies.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < source.Roles.Count; index++)
        {
            var role = source.Roles[index];

            if (role.Kind is GraphRoleKind.SourceFilter)
            {
                predicates.Visit(role.Expression);
            }
        }

        if (!predicates.IsLocal)
        {
            // WHY: A foreign root's unchanged EF filters participate in the same current
            // query. Writer ranges cannot stabilize a clock hidden in one of those filters.
            var dependencies = MySqlGraphSourceDependencies.CollectSource(source);
            predicates.Dependencies = dependencies;

            // WHY: The list is indexable; the index loop follows the loop rule for indexable collections that
            // are not arrays.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < dependencies.Count; index++)
            {
                if (ReferenceEquals(dependencies[index], source.Metadata))
                {
                    continue;
                }

                for (var entity = dependencies[index]; entity is not null; entity = entity.BaseType)
                {
                    foreach (var filter in entity.GetDeclaredQueryFilters())
                    {
                        predicates.Visit(filter.Expression);
                    }
                }
            }
        }

        return predicates;
    }

    /// <summary>Shares actual physical eligibility without certifying predicates or protected absence.</summary>
    internal static void ValidatePhysicalShape(
        IEntityType metadata
    )
    {
        var tables = MySqlGraphIdentityFacts
            .PhysicalTables(metadata)
            .ToArray();

        if (tables.Length != 1
            || metadata.GetViewName() is not null
            || metadata.IsOwned()
            || metadata
                .GetComplexProperties()
                .Any()
            || metadata
                .GetDerivedTypes()
                .Any()
            || metadata.GetMappingStrategy() is "TPT" or "TPC")
        {
            throw Unsupported("This current writer route requires one flat or selected leaf TPH physical source.");
        }

        var table = tables[0];

        if (metadata
            .Model
            .GetEntityTypes()
            .Any(other => other.GetRootType() != metadata.GetRootType()
                && StoreObjectIdentifier.Create(other, StoreObjectType.Table) == table))
        {
            throw Unsupported("A shared physical table requires its separately qualified writer read basis.");
        }
    }

    /// <summary>Checks existing locator roundtrip facts independently of any participation predicate.</summary>
    internal static void ValidatePhysicalLocator(
        IReadOnlyList<IProperty> locator
    )
    {
        // WHY: ValidatePhysicalLocator checks locator in stored order and stops at the first invalid coordinate.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var index = 0; index < locator.Count; index++)
        {
            var property = locator[index];

            if (property.IsNullable
                || !MySqlGraphIdentityFacts.PhysicalSeekMapping(property.GetRelationalTypeMapping()))
            {
                throw Unsupported("The physical writer cursor has no qualified lossless native roundtrip.");
            }
        }
    }

    /// <summary>Checks the closed native store profile before the actual reader qualifies its wire carrier.</summary>
    internal static void ValidateRawPhysicalLocator(
        IReadOnlyList<IProperty> locator
    )
    {
        // WHY: ValidateRawPhysicalLocator checks locator in stored order and stops at the first invalid coordinate.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var index = 0; index < locator.Count; index++)
        {
            var property = locator[index];

            // WHY: Current pages keep provider scalars before Host decoding. The separate ordinary
            // model-position route still requires its existing decoded roundtrip profile.
            if (property.IsNullable
                || !MySqlGraphIdentityFacts.PhysicalSeekStoreType(property.GetRelationalTypeMapping()))
            {
                throw Unsupported("The current native cursor has no qualified nonnullable closed store key.");
            }
        }
    }

    /// <summary>Recognizes row-local predicate inputs without evaluating getters or translating filter SQL.</summary>
    private sealed class PredicateShape : ExpressionVisitor
    {
        private readonly IEntityType _metadata;

        public PredicateShape(
            IEntityType metadata
        )
        {
            _metadata = metadata;
            IsLocal = true;
            IsStable = true;
            OperationsQualified = true;
            Dependencies = [];
        }

        internal bool IsLocal { get; private set; }
        internal bool IsStable { get; private set; }
        internal bool OperationsQualified { get; private set; }
        internal IReadOnlyList<IEntityType> Dependencies { get; set; }

        protected override Expression VisitMember(
            MemberExpression node
        )
        {
            if ((node.Member.DeclaringType == typeof(DateTime) || node.Member.DeclaringType == typeof(DateTimeOffset))
                && node.Member.Name is "Now" or "UtcNow" or "Today")
            {
                // WHY: Row locks cannot stabilize a SQL clock that changes participation between pages.
                IsLocal = false;
                IsStable = false;
            }

            if (node.Expression is { } target
                && (_metadata.ClrType.IsAssignableFrom(target.Type)
                    || target.Type.IsAssignableFrom(_metadata.ClrType))
                && (_metadata.FindNavigation(node.Member.Name) is not null
                    || _metadata.FindSkipNavigation(node.Member.Name) is not null))
            {
                IsLocal = false;
            }

            return base.VisitMember(node);
        }

        protected override Expression VisitMethodCall(
            MethodCallExpression node
        )
        {
            if (node.Method.DeclaringType == typeof(EF)
                && node.Method.Name == nameof(EF.Property))
            {
                if (node.Arguments[1] is not ConstantExpression { Value: string name }
                    || _metadata.FindNavigation(name) is not null
                    || _metadata.FindSkipNavigation(name) is not null)
                {
                    IsLocal = false;
                }
            }
            else
            {
                var owner = node.Method.DeclaringType;

                if (owner != typeof(string)
                    && owner != typeof(Math)
                    && owner != typeof(MathF)
                    && owner != typeof(Convert)
                    && !(owner == typeof(DbFunctionsExtensions)
                        && node.Method.Name == nameof(DbFunctionsExtensions.Like)))
                {
                    IsLocal = false;
                    OperationsQualified &= owner == typeof(Queryable)
                        || owner == typeof(Enumerable)
                        || owner == typeof(EntityFrameworkQueryableExtensions)
                        || (owner == typeof(DbContext) && node.Method.Name == nameof(DbContext.Set));
                }
            }

            return base.VisitMethodCall(node);
        }
    }
}
