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
