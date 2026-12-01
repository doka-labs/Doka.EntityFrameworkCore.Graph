namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Qualifies model shape while delegating graph, numeric, and temporal meaning to the core.</summary>
internal static partial class GraphModelValidator
{
    internal static void Validate(
        GraphBoundDefinition definition
    )
    {
        _ = new GraphRules(definition.Kind, definition.AllowSelfEdges, definition.IsMultigraph);

        if (!definition.IsMultigraph
            && definition.EdgeKeyType != typeof(SimpleEdgeKey<>).MakeGenericType(definition.NodeKeyType))
        {
            Canonical("A simple graph access must use SimpleEdgeKey<TNodeKey> as its edge key.");
        }

        if (definition.Sources.All(source => source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode)))
        {
            throw new GraphMappingException("A graph definition must declare an existing node population.");
        }

        if (definition.Declaration.FixedInstance is { } fixedInstance)
        {
            if (fixedInstance.KeyType != definition.GraphKeyType)
            {
                Canonical("The fixed instance key differs from the access graph-key type.");
            }

            ValidateCapture(fixedInstance.Instance.UntypedValue);

            if (definition.Sources.Any(source => source.Kind is GraphSourceKind.Instance
                || source.GraphKey is not null))
            {
                throw new GraphMappingException("A fixed graph instance cannot also select a mapped instance role.");
            }
        }
        else if (definition.Sources.All(source => source.Kind is not GraphSourceKind.Instance))
        {
            throw new GraphMappingException(
                "A graph must select a mapped instance population or an explicit fixed instance.");
        }

        // WHY: Keep ordered index access to validate selected coordinates in their existing order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < definition.Sources.Count; sourceIndex++)
        {
            var source = definition.Sources[sourceIndex];

            ValidateSourceIdentity(definition, source);
            ValidateSourceAssignments(source);

            if (source is { GraphOwned: true, Kind: GraphSourceKind.Window or GraphSourceKind.DurationSection })
            {
                ValidateOwnedRow(source);
            }
        }

        if (definition.PrivateInstanceProofs is { } proofs)
        {
            foreach (var instance in definition.Sources.Where(source => source.Kind is GraphSourceKind.Instance))
            {
                _ = PrivateProof(
                    definition.Declaration.PrivateInstanceProofs,
                    instance.Declaration.Version,
                    instance.Declaration.Incarnation);
            }

            if (definition.FixedInstanceKey is null
                && definition.Sources.All(source => source.Kind is not GraphSourceKind.Instance))
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.PrivateProofIncomplete,
                    $"Private instance proof table '{proofs.TableName}' has no complete instance address.");
            }
        }
    }

    internal static GraphPrivateProofDescriptor? PrivateProof(
        GraphPrivateProofDeclaration? proof,
        GraphSelection? hostVersion,
        GraphSelection? hostIncarnation
    )
    {
        if (proof is null)
        {
            return null;
        }

        if (proof.TableName is null
            || proof is { Version: false, Incarnation: false })
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.PrivateProofIncomplete,
                "Private proof storage requires an explicit table and at least one proof component.");
        }

        if ((proof.Version && hostVersion is not null)
            || (proof.Incarnation && hostIncarnation is not null))
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.PrivateProofConflict,
                "Host and private storage cannot own the same version or incarnation component.");
        }

        return new GraphPrivateProofDescriptor(proof.TableName, proof.Schema, proof.Version, proof.Incarnation);
    }
}
