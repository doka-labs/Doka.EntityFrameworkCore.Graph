namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains observed physical equality and its canonical coordinate transport codec.</summary>
internal sealed record GraphRelationalCoordinateFacts(
    GraphNativeValueFacts Value,
    string EqualityFamily,
    string? CollationIdentity
);

/// <summary>Shares native coordinate-family rules independently of the provider lease owner.</summary>
internal abstract class GraphRelationalCoordinateReadSession : GraphRelationalReadSession
{
    private Dictionary<IProperty, GraphRelationalCoordinateFacts>? _nativeCoordinates;

    private Dictionary<(GraphModelDescriptor, GraphKeyComponentDescriptor, IProperty?),
        GraphNativeValueFacts>? _workspaceCoordinates;

    /// <summary>Observes an actual source or installed workspace column through the native provider.</summary>
    protected abstract ValueTask<GraphRelationalCoordinateFacts> CaptureNativeCoordinateAsync(
        IProperty property,
        CancellationToken cancellationToken
    );

    /// <summary>Checks retained collation declarations against the observed native equality authority.</summary>
    protected abstract ValueTask ValidateDeclaredCoordinateAsync(
        GraphPropertyDescriptor declaration,
        GraphRelationalCoordinateFacts actual,
        CancellationToken cancellationToken
    );

    /// <summary>Qualifies a literal's native scalar type without inventing a source column.</summary>
    protected abstract ValueTask<GraphRelationalCoordinateFacts> CaptureVirtualCoordinateAsync(
        GraphKeyComponentDescriptor component,
        CancellationToken cancellationToken
    );

    internal override async ValueTask<GraphNativeValueFacts> QualifyWorkspaceCoordinateAsync(
        GraphModelDescriptor definition,
        GraphKeyComponentDescriptor component,
        CancellationToken cancellationToken,
        IProperty? workspaceColumn = null
    )
    {
        Validate(Execution, cancellationToken);
        var cacheKey = (definition, component, workspaceColumn);
        _workspaceCoordinates ??= [];

        if (_workspaceCoordinates.TryGetValue(cacheKey, out var known))
        {
            return known;
        }

        var members = CoordinateFamily(definition, component);
        GraphRelationalCoordinateFacts? selected = null;
        GraphRelationalCoordinateFacts? virtualDomain = null;

        // WHY: Qualify indexed coordinate members sequentially under the caller's cancellation token.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < members.Count; index++)
        {
            var member = members[index];
            var current = member.Property is { } mapped
                ? await PropertyCoordinateAsync(mapped.Metadata, cancellationToken)
                    .ConfigureAwait(false)
                : await CaptureVirtualCoordinateAsync(member, cancellationToken)
                    .ConfigureAwait(false);

            if (member.Property is { } declared)
            {
                await ValidateDeclaredCoordinateAsync(declared, current, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (member.Property is null)
            {
                virtualDomain ??= current;

                if (virtualDomain.EqualityFamily != current.EqualityFamily)
                {
                    throw DomainConflict();
                }

                continue;
            }

            if (selected is not null
                && !SameDomain(selected, current))
            {
                throw DomainConflict();
            }

            selected ??= current;
        }

        if (selected is not null
            && virtualDomain is not null
            && selected.EqualityFamily != virtualDomain.EqualityFamily)
        {
            throw DomainConflict();
        }

        // WHY: Virtual coordinates have no source column collation. When physical family members
        // exist, literals use that native family authority rather than an unrelated database default.
        selected ??= virtualDomain ?? throw DomainConflict();
        var carrier = workspaceColumn?.GetRelationalTypeMapping()
            ?? component.NativeMapping
            ?? throw DomainConflict();

        if (workspaceColumn is not null
            && definition.Workset.IsInstalled)
        {
            var installed = await PropertyCoordinateAsync(workspaceColumn, cancellationToken)
                .ConfigureAwait(false);

            if (!SameDomain(selected, installed))
            {
                throw DomainConflict();
            }
        }

        // WHY: The compiled carrier already joins all declared scalar capacities and codecs. Native
        // catalog observations qualify that declaration and supply actual equality/collation; replacing
        // the carrier by one narrower member would truncate other members during parameter binding.
        var result = new GraphNativeValueFacts(
            carrier.StoreType,
            carrier.Converter?.ProviderClrType ?? carrier.ClrType,
            carrier.Size,
            carrier.Precision,
            carrier.Scale,
            carrier.IsUnicode,
            selected.Value.Collation,
            carrier.Converter)
        {
            Mapping = carrier,
            CollationSchema = selected.Value.CollationSchema,
            CharacterSet = selected.Value.CharacterSet,
            IsColumnTypeConfigured = true,
        };

        _workspaceCoordinates.Add(cacheKey, result);

        return result;
    }

    /// <summary>Observes one authorized physical mutation field through the existing native catalog owner.</summary>
    internal async ValueTask<GraphRelationalCoordinateFacts> CapturePhysicalCoordinateAsync(
        GraphModelDescriptor definition,
        IProperty property,
        CancellationToken cancellationToken
    )
    {
        Validate(Execution, cancellationToken);
        if (!ReferenceEquals(property.DeclaringType.Model, Context.Model)
            || GraphRelationalMutationPhysicalSources
                .All(definition)
                .All(source => !source
                    .Metadata
                    .GetProperties()
                    .Contains(property)))
        {
            throw DomainConflict();
        }

        return await PropertyCoordinateAsync(property, cancellationToken)
            .ConfigureAwait(false);
    }

    private async ValueTask<GraphRelationalCoordinateFacts> PropertyCoordinateAsync(
        IProperty property,
        CancellationToken cancellationToken
    )
    {
        _nativeCoordinates ??= [];

        if (_nativeCoordinates.TryGetValue(property, out var facts))
        {
            return facts;
        }

        var captured = await CaptureNativeCoordinateAsync(property, cancellationToken)
            .ConfigureAwait(false);

        Validate(Execution, cancellationToken);
        _nativeCoordinates.Add(property, captured);

        return captured;
    }

    private static bool SameDomain(
        GraphRelationalCoordinateFacts first,
        GraphRelationalCoordinateFacts second
    ) => first.EqualityFamily == second.EqualityFamily && first.CollationIdentity == second.CollationIdentity;

    private static List<GraphKeyComponentDescriptor> CoordinateFamily(
        GraphModelDescriptor definition,
        GraphKeyComponentDescriptor selected
    )
    {
        var graph = new List<GraphKeyDescriptor>();
        var nodes = new List<GraphKeyDescriptor>();
        var edges = new List<GraphKeyDescriptor>();

        // WHY: Inspect the indexed source description before gathering each source's native coordinate family.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < definition.Sources.Count; index++)
        {
            var source = definition.Sources[index];
            var structural = source.Kind is GraphSourceKind.Instance
                or GraphSourceKind.Node
                or GraphSourceKind.HostNode
                or GraphSourceKind.Edge;

            if (structural || Contains(source.GraphKey, selected))
            {
                Add(graph, source.GraphKey);
            }

            if (source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
            {
                Add(nodes, source.Key);
            }
            else if (source.Kind is GraphSourceKind.Edge)
            {
                Add(edges, source.Key);
                Add(nodes, source.SourceKey);
                Add(nodes, source.TargetKey);
            }

            // WHY: Inspect indexed source roles while preserving their structural and selected-key domain checks.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var roleIndex = 0; roleIndex < source.Roles.Count; roleIndex++)
            {
                var role = source.Roles[roleIndex];

                if (!structural
                    && !Contains(role.KeyBinding, selected))
                {
                    continue;
                }

                // WHY: Only selected feature-owner roles extend node or edge domains; other roles add no family.
                var family = role.Kind switch
                {
                    GraphRoleKind.WindowNodeOwner or GraphRoleKind.RecurrenceNodeOwner => nodes,
                    GraphRoleKind.WindowEdgeOwner
                        or GraphRoleKind.RecurrenceEdgeOwner
                        or GraphRoleKind.DurationEdgeOwner => edges,
                    _ => null,
                };

                if (family is not null)
                {
                    Add(family, role.KeyBinding);
                }
            }
        }

        // WHY: Ordinary structural work must not read or validate unselected temporal feature owners.
        // An explicit feature read selects its own component and joins only that additional native domain.
        var results = new List<GraphKeyComponentDescriptor>();
        Gather(graph, selected, results);
        Gather(nodes, selected, results);
        Gather(edges, selected, results);

        if (results.Count != 0)
        {
            return results;
        }

        // WHY: Rule identities are local to their declared recurrence source. Its exception owners
        // share that native domain, but unrelated rules and ordinary structural reads do not.
        foreach (var recurrence in definition.Sources.Where(source => source.Kind is GraphSourceKind.Recurrence))
        {
            var rules = new List<GraphKeyDescriptor>();

            foreach (var role in recurrence.Roles.Where(role => role.Kind is GraphRoleKind.RecurrenceRuleKey))
            {
                Add(rules, role.KeyBinding);
            }

            // WHY: Inspect the indexed source inventory for owners of this recurrence's rule domain.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < definition.Sources.Count; sourceIndex++)
            {
                var source = definition.Sources[sourceIndex];
                foreach (var role in source.Roles.Where(role => role.Kind is GraphRoleKind.WindowRuleOwner
                    && StringComparer.Ordinal.Equals(role.RelatedSource, recurrence.Path)))
                {
                    Add(rules, role.KeyBinding);
                }
            }

            Gather(rules, selected, results);
        }

        return results.Count == 0
            ? throw DomainConflict()
            : results;
    }

    private static bool Contains(
        GraphKeyDescriptor? key,
        GraphKeyComponentDescriptor selected
    ) => key?.Components.Any(component => ReferenceEquals(component, selected)) is true;

    private static void Add(
        List<GraphKeyDescriptor> keys,
        GraphKeyDescriptor? key
    )
    {
        if (key is not null)
        {
            keys.Add(key);
        }
    }

    private static void Gather(
        List<GraphKeyDescriptor> family,
        GraphKeyComponentDescriptor selected,
        List<GraphKeyComponentDescriptor> result
    )
    {
        if (family.All(key => key.Components.All(component => !ReferenceEquals(component, selected))))
        {
            return;
        }

        // WHY: Check each indexed family key against the selected component before adding its coordinate.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < family.Count; index++)
        {
            var key = family[index];

            if (selected.Index >= key.Components.Count
                || key.Components[selected.Index].ClrType != selected.ClrType)
            {
                throw DomainConflict();
            }

            var component = key.Components[selected.Index];

            if (!result.Contains(component))
            {
                result.Add(component);
            }
        }
    }

    protected static bool SameAsciiIdentifier(
        string first,
        string second
    )
    {
        if (first.Length != second.Length)
        {
            return false;
        }

        for (var index = 0; index < first.Length; index++)
        {
            var left = first[index];
            var right = second[index];
            left = left is >= 'a' and <= 'z'
                ? (char)(left - ('a' - 'A'))
                : left;

            right = right is >= 'a' and <= 'z'
                ? (char)(right - ('a' - 'A'))
                : right;

            if (left != right)
            {
                return false;
            }
        }

        return true;
    }

    protected static GraphQueryException DomainConflict() => new(
        GraphQueryFailureReason.UnsupportedCombination,
        "The actual native coordinate family and workspace do not share a qualified lossless equality domain.");

    protected static IReadOnlyList<GraphRelationalColumnAddress> ColumnAddresses(
        IProperty property
    )
    {
        var result = new List<GraphRelationalColumnAddress>();

        foreach (var mapping in property.GetTableColumnMappings())
        {
            var table = mapping.TableMapping.Table;
            var address = new GraphRelationalColumnAddress(table.Schema, table.Name, mapping.Column.Name);

            if (!result.Contains(address))
            {
                result.Add(address);
            }
        }

        return result.Count > 0
            ? result
            : throw DomainConflict();
    }

    protected static GraphNativeValueFacts MappedValue(
        RelationalTypeMapping mapping,
        string? collation,
        string? collationSchema = null
    ) => new(
        mapping.StoreType,
        mapping.Converter?.ProviderClrType ?? mapping.ClrType,
        mapping.Size,
        mapping.Precision,
        mapping.Scale,
        mapping.IsUnicode,
        collation,
        mapping.Converter)
    {
        Mapping = mapping,
        CollationSchema = collationSchema,
        IsColumnTypeConfigured = true,
    };
}

/// <summary>Names a real mapped column without retaining source row values or SQL fragments.</summary>
internal sealed record GraphRelationalColumnAddress(
    string? Schema,
    string Table,
    string Column
);
