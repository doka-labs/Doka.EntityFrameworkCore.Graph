namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Resolves declared auxiliary ownership without manufacturing source or writer protection.</summary>
internal static class GraphSourceScope
{
    /// <summary>Returns the declared source-to-structural-owner chain.</summary>
    internal static IReadOnlyList<GraphSourceDescriptor> Resolve(
        GraphModelDescriptor definition,
        GraphSourceDescriptor source
    ) => Resolve(
        definition.Sources,
        source,
        definition.FixedInstanceKey is not null,
        static value => (value.Path, value.OwnerPath, value.Kind, value.GraphKey is not null));

    /// <summary>Applies the same scope rule before ordinary model binding is finalized.</summary>
    internal static IReadOnlyList<GraphBoundSource> Resolve(
        GraphBoundDefinition definition,
        GraphBoundSource source
    ) => Resolve(
        definition.Sources,
        source,
        definition.FixedInstanceKey is not null,
        static value => (value.Path, value.Owner?.Path, value.Kind, value.GraphKey is not null));

    /// <summary>Selects the exact owner and declared principal closure for one actual source.</summary>
    internal static IReadOnlyList<GraphSourceDescriptor> RequiredSources(
        GraphModelDescriptor definition,
        GraphSourceDescriptor source
    ) => RequiredSources(definition, new[] { source });

    /// <summary>Returns the full required metadata closure in the definition's original declaration order.</summary>
    /// <param name="definition">The definition containing every requested source.</param>
    /// <param name="sources">Requested source instances belonging to this definition; CLR types do not identify
    /// sources.</param>
    internal static IReadOnlyList<GraphSourceDescriptor> RequiredSources(
        GraphModelDescriptor definition,
        IReadOnlyList<GraphSourceDescriptor> sources
    )
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(sources);
        var selected = new HashSet<GraphSourceDescriptor>(ReferenceEqualityComparer.Instance);
        var pending = new List<GraphSourceDescriptor>(sources);

        // WHY: Keep ordered index access to select required sources and owner chains in their existing indexed order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < pending.Count; index++)
        {
            var chain = Resolve(definition, pending[index]);

            // WHY: Keep ordered index access to select required sources and owner chains in their existing indexed
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var level = 0; level < chain.Count; level++)
            {
                var current = chain[level];

                if (!selected.Add(current))
                {
                    continue;
                }

                AddPrincipal(current.GraphKey);
                AddPrincipal(current.Key);
                AddPrincipal(current.SourceKey);
                AddPrincipal(current.TargetKey);

                // WHY: Keep ordered index access to select required sources and owner chains in their existing indexed
                // order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var role = 0; role < current.Roles.Count; role++)
                {
                    AddPrincipal(current.Roles[role].KeyBinding);
                }
            }
        }

        var result = new List<GraphSourceDescriptor>(selected.Count);

        // WHY: Metadata discovery order can differ for recursive principals. Consumers receive
        // one deterministic declaration order without introducing another source/role registry.
        // WHY: Append selected sources by their definition indices so recursive discovery cannot reorder the result.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < definition.Sources.Count; index++)
        {
            var source = definition.Sources[index];

            if (selected.Contains(source))
            {
                result.Add(source);
            }
        }

        return result.AsReadOnly();

        void AddPrincipal(
            GraphKeyDescriptor? key
        )
        {
            if (key?.BindingKind is not GraphEndpointBindingKind.PrincipalJoin)
            {
                return;
            }

            GraphSourceDescriptor? principal = null;

            // WHY: Keep ordered index access to select required sources and owner chains in their existing indexed
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < definition.Sources.Count; index++)
            {
                var candidate = definition.Sources[index];

                if (key.PrincipalSourcePath is not null
                    && StringComparer.Ordinal.Equals(candidate.Path, key.PrincipalSourcePath))
                {
                    if (principal is not null)
                    {
                        throw Invalid("A declared principal path must identify one actual source.");
                    }

                    principal = candidate;
                }
            }

            pending.Add(principal ?? throw Invalid("A principal join omits its actual declared source path."));
        }
    }

    /// <summary>Identifies declared opaque simple-edge owner chains that need an admitted child image.</summary>
    /// <remarks>The shape grants no inverse, native translation or source-read permission.</remarks>
    internal static bool RequiresOwnerImage(
        GraphModelDescriptor definition,
        GraphSourceDescriptor source
    )
    {
        if (!InspectOwnerChain(definition.IsMultigraph, definition.Sources, source, source.Kind))
        {
            return false;
        }

        return RequiresOwnerImage(
            Resolve(definition, source),
            static item => item.Kind,
            static item =>
            {
                var key = OwnerRole(item)
                    .KeyBinding!;

                return OpaqueSimpleOwner(
                    key.CanonicalType,
                    key.Components.Count,
                    key.Components.Count == 1
                        ? key.Components[0].Path.Count
                        : -1);
            });
    }

    /// <summary>Uses the same pure owner-chain shape before indexed installed rows are declared.</summary>
    internal static bool RequiresOwnerImage(
        GraphBoundDefinition definition,
        GraphBoundSource source
    )
    {
        if (!InspectOwnerChain(definition.IsMultigraph, definition.Sources, source, source.Kind))
        {
            return false;
        }

        return RequiresOwnerImage(
            Resolve(definition, source),
            static item => item.Kind,
            static item =>
            {
                var key = OwnerRole(item)
                    .KeyBinding!;

                return OpaqueSimpleOwner(
                    key.CanonicalType,
                    key.Components.Count,
                    key.Components.Count == 1
                        ? key.Components[0].Path.Count
                        : -1);
            });
    }

    private static bool InspectOwnerChain<TSource>(
        bool multigraph,
        IReadOnlyList<TSource> sources,
        TSource source,
        GraphSourceKind kind
    )
        where TSource : class
    {
        // WHY: Search the indexed definition for this exact source before applying its owner-image rule.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < sources.Count; index++)
        {
            if (ReferenceEquals(sources[index], source))
            {
                return !multigraph && IsAuxiliary(kind);
            }
        }

        throw Invalid("An owner-image decision requires an actual source in its complete definition.");
    }

    private static bool RequiresOwnerImage<TSource>(
        IReadOnlyList<TSource> chain,
        Func<TSource, GraphSourceKind> kind,
        Func<TSource, bool> opaque
    )
    {
        for (var index = 0; index + 1 < chain.Count; index++)
        {
            if (kind(chain[index + 1]) is GraphSourceKind.Edge
                && opaque(chain[index]))
            {
                return true;
            }
        }

        return false;
    }

    private static bool OpaqueSimpleOwner(
        Type type,
        int count,
        int path
    ) => type.IsConstructedGenericType
        && type.GetGenericTypeDefinition() == typeof(SimpleEdgeKey<>)
        && count == 1
        && path == 0;

    /// <summary>Identifies the three declared sources whose canonical scope can come from an actual owner.</summary>
    internal static bool IsAuxiliary(
        GraphSourceKind kind
    ) => kind is GraphSourceKind.Window or GraphSourceKind.Recurrence or GraphSourceKind.DurationSection;

    /// <summary>Gets the existing canonical owner role belonging to this source's exact declared parent.</summary>
    internal static GraphRoleDescriptor OwnerRole(
        GraphSourceDescriptor source
    ) => OwnerRole(
        source.Kind,
        source.OwnerPath,
        source.Roles,
        static role => (role.Kind, role.RelatedSource, role.KeyBinding is not null));

    /// <summary>Shares the same exact parent-role rule with schema and native-fact compilation.</summary>
    internal static GraphBoundRole OwnerRole(
        GraphBoundSource source
    ) => OwnerRole(
        source.Kind,
        source.Owner?.Path,
        source.Roles,
        static role => (role.Kind, role.RelatedSource?.Path, role.KeyBinding is not null));

    private static TRole OwnerRole<TRole>(
        GraphSourceKind kind,
        string? ownerPath,
        IReadOnlyList<TRole> roles,
        Func<TRole, (GraphRoleKind Kind, string? OwnerPath, bool HasKey)> facts
    )
        where TRole : class
    {
        if (!IsAuxiliary(kind)
            || ownerPath is null)
        {
            throw Invalid("Only a declared auxiliary source has a canonical parent role.");
        }

        TRole? selected = null;

        // WHY: Keep ordered index access to resolve the first stored role satisfying the owner contract.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < roles.Count; index++)
        {
            var candidate = roles[index];
            var selectedFacts = facts(candidate);

            var parentRole = kind switch
            {
                GraphSourceKind.Window => selectedFacts.Kind is GraphRoleKind.WindowNodeOwner
                    or GraphRoleKind.WindowEdgeOwner
                    or GraphRoleKind.WindowRuleOwner,
                GraphSourceKind.Recurrence => selectedFacts.Kind is GraphRoleKind.RecurrenceNodeOwner
                    or GraphRoleKind.RecurrenceEdgeOwner,
                GraphSourceKind.DurationSection => selectedFacts.Kind is GraphRoleKind.DurationEdgeOwner,
                _ => false,
            };

            if (parentRole
                && selectedFacts is { HasKey: true, OwnerPath: not null }
                && StringComparer.Ordinal.Equals(selectedFacts.OwnerPath, ownerPath))
            {
                if (selected is not null)
                {
                    throw Invalid("An auxiliary source requires one complete canonical parent role.");
                }

                selected = candidate;
            }
        }

        return selected ?? throw Invalid("An auxiliary source omits its declared canonical parent role.");
    }

    private static ReadOnlyCollection<TSource> Resolve<TSource>(
        IReadOnlyList<TSource> sources,
        TSource source,
        bool fixedInstance,
        Func<TSource, (string Path, string? OwnerPath, GraphSourceKind Kind, bool HasGraphKey)> facts
    )
        where TSource : class
    {
        if (!sources.Any(candidate => ReferenceEquals(candidate, source)))
        {
            throw Invalid("An owner chain must start with an actual source in its complete definition.");
        }

        var result = new List<TSource>();
        var seen = new HashSet<TSource>(ReferenceEqualityComparer.Instance);
        var current = source;

        while (true)
        {
            if (!seen.Add(current))
            {
                throw Invalid("An auxiliary source owner chain cannot contain a cycle.");
            }

            result.Add(current);
            var selected = facts(current);

            if (!IsAuxiliary(selected.Kind))
            {
                if (selected.OwnerPath is not null
                    || selected.Kind is not (GraphSourceKind.Instance
                        or GraphSourceKind.Node
                        or GraphSourceKind.HostNode
                        or GraphSourceKind.Edge)
                    || (!fixedInstance && !selected.HasGraphKey))
                {
                    throw Invalid("An auxiliary owner chain must end at a graph-scoped structural source.");
                }

                return result.AsReadOnly();
            }

            TSource? owner = null;

            // WHY: A path is resolved only against this definition. A same-typed root elsewhere
            // cannot substitute an owner, and malformed manifests cannot choose the first duplicate.
            // WHY: Keep ordered index access to resolve source membership in its existing order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < sources.Count; index++)
            {
                var candidate = sources[index];

                if (selected.OwnerPath is not null
                    && StringComparer.Ordinal.Equals(
                        facts(candidate)
                            .Path,
                        selected.OwnerPath))
                {
                    if (owner is not null)
                    {
                        throw Invalid("An auxiliary source requires one unambiguous actual owner path.");
                    }

                    owner = candidate;
                }
            }

            current = owner ?? throw Invalid("An auxiliary source requires its existing declared owner.");
        }
    }

    private static GraphMappingException Invalid(
        string message
    ) => new(GraphMappingFailureReason.InvalidManifest, message);
}
