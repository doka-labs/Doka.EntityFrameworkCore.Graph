namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes finite declared writer coverage without claiming a baseline or save permission.</summary>
internal sealed class GraphHostReadProofDescriptor
{
    internal GraphHostReadProofDescriptor(
        string name,
        Type domainKeyType,
        string? ownerPath,
        bool privateOwner,
        IReadOnlyList<string> sourcePaths,
        IReadOnlyList<GraphHostReadDependencyDescriptor> dependencies,
        GraphSourceDescriptor? ownerSource = null,
        GraphPrivateProofDescriptor? definitionPrivateProofs = null
    )
    {
        Name = name;
        DomainKeyType = domainKeyType;
        OwnerPath = ownerPath;
        PrivateOwner = privateOwner;

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        SourcePaths = Array.AsReadOnly(sourcePaths.ToArray());

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        Dependencies = Array.AsReadOnly(dependencies.ToArray());
        OwnerSource = ownerSource;
        DefinitionPrivateProofs = definitionPrivateProofs;
        VersionOwner = Component(GraphRoleKind.Version, proof => proof.Version);
        IncarnationOwner = Component(GraphRoleKind.Incarnation, proof => proof.Incarnation);

        GraphHostReadProofComponentDescriptor? Component(
            GraphRoleKind kind,
            Func<GraphPrivateProofDescriptor, bool> selected
        )
        {
            var candidates = new List<GraphHostReadProofComponentDescriptor>(3);

            // WHY: Append matching mapped components before considering private proof components in this same candidate
            // list.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var role in ownerSource?.Roles.Where(role => role.Kind == kind) ?? [])
            {
                candidates.Add(new GraphHostReadProofComponentDescriptor(role, null, ownerPath));
            }

            if (ownerSource?.PrivateProofs is { } sourcePrivate
                && selected(sourcePrivate))
            {
                candidates.Add(new GraphHostReadProofComponentDescriptor(null, sourcePrivate, ownerPath));
            }

            if (definitionPrivateProofs is { } globalPrivate
                && selected(globalPrivate))
            {
                candidates.Add(new GraphHostReadProofComponentDescriptor(null, globalPrivate, null));
            }

            // WHY: Missing or duplicate ownership remains unbound until the common validator
            // rejects it; declaration order never chooses a winning component implicitly.
            return candidates.Count == 1
                ? candidates[0]
                : null;
        }
    }

    internal string Name { get; }
    internal Type DomainKeyType { get; }
    internal string? OwnerPath { get; }
    internal bool PrivateOwner { get; }
    internal IReadOnlyList<string> SourcePaths { get; }
    internal IReadOnlyList<GraphHostReadDependencyDescriptor> Dependencies { get; }

    /// <summary>Gets the exact selected instance source; null means explicitly selected global private
    /// ownership.</summary>
    internal GraphSourceDescriptor? OwnerSource { get; }

    /// <summary>Gets existing global private components, without granting them precedence over source
    /// components.</summary>
    internal GraphPrivateProofDescriptor? DefinitionPrivateProofs { get; }

    /// <summary>Gets the one validated existing version component and its exact storage-owner address.</summary>
    internal GraphHostReadProofComponentDescriptor? VersionOwner { get; }

    /// <summary>Gets the one validated existing incarnation component and its exact storage-owner address.</summary>
    internal GraphHostReadProofComponentDescriptor? IncarnationOwner { get; }

    internal GraphRoleDescriptor? HostVersion => VersionOwner?.HostRole;
    internal GraphRoleDescriptor? HostIncarnation => IncarnationOwner?.HostRole;

    /// <summary>Resolves existing component references once without copying or reinterpreting their roles.</summary>
    internal GraphHostReadProofDescriptor BindOwner(
        IReadOnlyList<GraphSourceDescriptor> sources,
        GraphPrivateProofDescriptor? privateInstanceProofs
    )
    {
        var owner = OwnerPath is null
            ? null
            : sources.SingleOrDefault(source => source.Path == OwnerPath);

        return new GraphHostReadProofDescriptor(
            Name,
            DomainKeyType,
            OwnerPath,
            PrivateOwner,
            SourcePaths,
            Dependencies,
            owner,
            privateInstanceProofs);
    }

    internal GraphHostReadProofDescriptor Rebind(
        IModel model
    ) => new(
        Name,
        DomainKeyType,
        OwnerPath,
        PrivateOwner,
        SourcePaths,
        Dependencies
            .Select(dependency => dependency.Rebind(model))
            .ToArray());
}

/// <summary>References exactly one existing host role or private component and its qualified source address.</summary>
internal sealed record GraphHostReadProofComponentDescriptor(
    GraphRoleDescriptor? HostRole,
    GraphPrivateProofDescriptor? PrivateProofs,
    string? SourcePath
);

/// <summary>Retains one projection for both old/current domains and its complete finite write footprint.</summary>
internal sealed class GraphHostReadDependencyDescriptor
{
    internal GraphHostReadDependencyDescriptor(
        IEntityType metadata,
        GraphKeyDescriptor domainKey,
        IReadOnlyList<GraphPropertyDescriptor> physicalLocator,
        IReadOnlyList<GraphPropertyDescriptor> writeProperties
    )
    {
        Metadata = metadata;
        DomainKey = domainKey;

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        PhysicalLocator = Array.AsReadOnly(physicalLocator.ToArray());

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        WriteProperties = Array.AsReadOnly(writeProperties.ToArray());
    }

    internal IEntityType Metadata { get; }
    internal GraphKeyDescriptor DomainKey { get; }

    /// <summary>Gets the complete actual physical writer address, independently of canonical domain identity.</summary>
    internal IReadOnlyList<GraphPropertyDescriptor> PhysicalLocator { get; }

    /// <summary>Gets the conservative mapped write footprint; source predicates are not parsed to shrink it.</summary>
    internal IReadOnlyList<GraphPropertyDescriptor> WriteProperties { get; }

    internal GraphHostReadDependencyDescriptor Rebind(
        IModel model
    ) => new(
        model.FindEntityType(Metadata.Name)
        ?? throw new GraphMappingException(
            GraphMappingFailureReason.InvalidManifest,
            "A declared host-read dependency root is missing."),
        DomainKey.Rebind(model),
        PhysicalLocator
            .Select(property => property.Rebind(model))
            .ToArray(),
        WriteProperties
            .Select(property => property.Rebind(model))
            .ToArray());
}

/// <summary>Links one actual writer entry to an existing definition and its old/current domain projection.</summary>
internal sealed class GraphHostReadDomainBinding
{
    internal GraphHostReadDomainBinding(
        GraphModelDescriptor definition,
        GraphHostReadProofDescriptor proof,
        GraphHostReadDependencyDescriptor dependency,
        IReadOnlyDictionary<IProperty, IProperty> properties,
        IReadOnlyList<IProperty> selectedWriteProperties,
        GraphSourceDescriptor? source = null,
        GraphKeyDescriptor? inputKey = null,
        IReadOnlyList<GraphSourceDescriptor>? sourceScope = null
    )
    {
        Definition = definition;
        Proof = proof;
        Dependency = dependency;
        Source = source;
        InputKey = inputKey ?? dependency.DomainKey;
        SourceScope = sourceScope is null
            ? Array.Empty<GraphSourceDescriptor>()

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            : Array.AsReadOnly(sourceScope.ToArray());

        Properties = new ReadOnlyDictionary<IProperty, IProperty>(
            properties.ToDictionary(pair => pair.Key, pair => pair.Value));

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        SelectedWriteProperties = Array.AsReadOnly(selectedWriteProperties.ToArray());
    }

    internal GraphModelDescriptor Definition { get; }
    internal GraphHostReadProofDescriptor Proof { get; }
    internal GraphHostReadDependencyDescriptor Dependency { get; }

    /// <summary>Gets the exact covered source or mapped owner; null identifies an explicit dependency.</summary>
    internal GraphSourceDescriptor? Source { get; }

    /// <summary>Gets actual row coordinates; inherited scopes capture the canonical parent identity first.</summary>
    internal GraphKeyDescriptor InputKey { get; }

    /// <summary>Gets the exact compiled source-to-structural-owner chain, without inheriting proof coverage.</summary>
    internal IReadOnlyList<GraphSourceDescriptor> SourceScope { get; }

    /// <summary>Requires native parent-domain resolution when this variable source has no own scope column.</summary>
    internal bool RequiresOwnerResolution => Source is { GraphKey: null }
        && Definition.FixedInstanceKey is null;

    /// <summary>Gets only this binding's consumed write slots, projected to the actual entry's aliases.</summary>
    internal IReadOnlyList<IProperty> SelectedWriteProperties { get; }

    /// <summary>Maps declared slots to the actual entry's slots; missing aliases cannot authorize a
    /// projection.</summary>
    internal IReadOnlyDictionary<IProperty, IProperty> Properties { get; }

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    /// <summary>Projects every canonical coordinate through this binding's actual property aliases.</summary>
    /// <typeparam name="TState">The caller's finite value reader state.</typeparam>
    /// <param name="state">The existing frozen row or input state.</param>
    /// <param name="read">Reads one actual property; the caller retains snapshot and unknown-value rules.</param>
    /// <returns>All components in the existing canonical key order, including explicit literals.</returns>
    internal object?[] ProjectComponents<TState>(
        TState state,
        Func<TState, IProperty, object?> read
    )
    {
        ArgumentNullException.ThrowIfNull(read);
        var key = InputKey;
        var components = new object?[key.Components.Count];

        for (var index = 0; index < components.Length; index++)
        {
            var component = key.Components[index];

            if (component.Property is { } property)
            {
                if (!Properties.TryGetValue(property.Metadata, out var actual))
                {
                    throw GraphHostProofSavePlan.Invalid(
                        "An actual Host row cannot project every declared domain coordinate.");
                }

                components[index] = read(state, actual);
            }
            else
            {
                components[index] = component.Literal!.Value;
            }
        }

        return components;
    }
}
