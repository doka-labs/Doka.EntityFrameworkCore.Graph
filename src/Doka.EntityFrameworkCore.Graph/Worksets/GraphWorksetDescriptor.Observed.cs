namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphWorksetDescriptor
{
    /// <summary>Captures the complete installed node workspace before native metadata is finalized.</summary>
    internal static IEnumerable<IConventionEntityType> NodeStorageEntitiesFor(
        GraphBoundDefinition definition
    )
    {
        if (definition.Declaration.Workset is null)
        {
            return [];
        }

        var model = definition.Sources[0].EntityType.Model;
        var prefix = Name(definition.Identity);

        return s_installedNodeRoles.Select(role =>
            model.FindEntityType(prefix + ":" + role)
            ?? throw Invalid("An explicitly installed node workspace role is absent."));
    }

    /// <summary>Gets the same finite inventory before native model capture.</summary>
    internal static IEnumerable<IConventionEntityType> InstalledObservedEntitiesFor(
        GraphBoundDefinition definition
    )
    {
        if (definition.Declaration.Workset is null)
        {
            return [];
        }

        var sources = GraphInstalledObservedLayout.Sources(definition);
        var model = definition.Sources[0].EntityType.Model;
        var prefix = Name(definition.Identity);

        return sources.Count == 0
            ? []
            : new[] { ObservedOwnerName(prefix) }
                .Concat(sources.Select(source => ObservedRowName(prefix, source.Path)))
                .Select(name => model.FindEntityType(name)
                    ?? throw Invalid("A declared installed observed owner or source row is missing."));
    }

    internal GraphInstalledObservedLayout InstalledObserved(
        GraphObservedRelationLayout layout
    ) => GraphInstalledObservedLayout.Bind(this, _sources, layout);

    /// <summary>Reads the retained provider fact for this actual mapped staging field, never a caller flag.</summary>
    internal string? ExpectedStagingDefault(
        IProperty property
    )
    {
        var table = StoreObjectIdentifier.Create((IEntityType)property.DeclaringType, StoreObjectType.Table)
            ?? throw Invalid("An installed observed field requires its actual mapped table.");

        var fact = _nativeFacts?.Properties.SingleOrDefault(candidate =>
                candidate.EntityName == property.DeclaringType.Name
                && candidate.PropertyName == property.Name
                && candidate.TableName == table.Name
                && candidate.Schema == table.Schema)
            ?? throw Invalid("An installed observed field requires its captured native column facts.");

        return fact.ExpectedStagingDefaultSql;
    }

    /// <summary>Checks every real purpose against the exact finite mapped inventory before publication.</summary>
    internal void ValidateInstalledObserved(
        GraphModelDescriptor definition
    )
    {
        var expected = InstalledObservedEntities.ToArray();
        var actual = Entities
            .Where(entity => entity.Name == ObservedOwnerEntityName
                || entity.Name.StartsWith(Prefix + ":Observed:", StringComparison.Ordinal))
            .ToArray();

        if (!actual
            .ToHashSet()
            .SetEquals(expected))
        {
            throw Invalid("The installed observed inventory differs from its actually consumed source layouts.");
        }

        if (expected.Length == 0)
        {
            return;
        }

        if (definition.NativeFacts?.Indexes.Any(index => expected.Any(entity => entity.Name == index.EntityName)
            && (index.HasPrefixLengths
                || index.HasUnsupportedOptions
                || index.Filter is not null
                || index.FullText
                || index.Spatial
                || index.WithoutOverlaps)) is true)
        {
            throw Invalid("Installed observed lookup metadata cannot substitute prefixes or specialized indexes.");
        }

        var consumed = GraphInstalledObservedLayout.Sources(
            _definition
            ?? throw Invalid("Installed observed inventory requires its actual definition."));

        // WHY: Validate the captured indexed inventory before checking its incoming endpoint layouts.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < consumed.Count; index++)
        {
            var source = consumed[index];
            if (GraphSourceScope.RequiresOwnerImage(definition, source))
            {
                _ = InstalledObserved(AdmittedLayout(definition, source, GraphSourceScope.OwnerRole(source)));
            }
        }

        // WHY: The indexed source description determines which dependent endpoint layouts are consumed.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _sources.Count; index++)
        {
            var dependent = _sources[index];
            foreach (var (_, endpoint) in KeySlots(dependent))
            {
                if (endpoint.NavigationName is not null
                    && consumed.Any(source =>
                        source.Path == endpoint.PrincipalSourcePath
                        && source.Metadata.Name == endpoint.PrincipalEntityName))
                {
                    _ = InstalledObserved(ObservedLayout(definition, dependent, endpoint));
                }
            }
        }
    }
}
