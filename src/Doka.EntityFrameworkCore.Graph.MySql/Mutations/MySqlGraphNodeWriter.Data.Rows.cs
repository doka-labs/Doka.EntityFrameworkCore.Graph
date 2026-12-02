namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphNodeWriter
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    private sealed partial class DataUnit<TGraphKey, TNodeKey, TEdgeKey, TData>
    {
        /// <summary>Reads the requested data change as validated claims over the addressed node source.</summary>
        private GraphMutationValues.Claims ReadClaims(
            GraphSourceDescriptor source
        )
        {
            var claims = _request.Changes is { } change
                ? GraphMutationValues.ReadChanges(
                    source,
                    _request.Mapping,
                    change(new GraphDataChanges<TData>())
                    ?? throw new ArgumentException("The node data change callback returned null."),
                    Execution)
                : new GraphMutationValues.Input<TData>(_request.Mapping, _request.Values).Read(source, Execution);

            Claims = claims;
            ValidateAssignments(source, claims);

            return claims;
        }

        /// <summary>Rejects assignments that would change node identity or proof-owned values.</summary>
        private static void ValidateAssignments(
            GraphSourceDescriptor source,
            GraphMutationValues.Claims claims
        )
        {
            var graphProperties = source.GraphKey?.Properties;
            var nodeProperties = source.Key!.Properties;

            // WHY: Borrow the actual dictionary keys; indexed metadata checks avoid a captured validation
            // predicate and deferred Concat/Select iterators without materializing another collection.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var property in claims.Values.Keys)
            {
                if (property.IsPrimaryKey()
                    || IsStructuralProperty(graphProperties, nodeProperties, property)
                    || property.GetAfterSaveBehavior() is not PropertySaveBehavior.Save
                    || IsProofProperty(source.Roles, property))
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.InvalidRequest,
                        "Node data cannot change structural identity, proof components or a nonwritable destination.");
                }
            }
        }

        /// <summary>Preserves graph-then-node key membership using the original CLR property equality.</summary>
        private static bool IsStructuralProperty(
            IReadOnlyList<GraphPropertyDescriptor>? graphProperties,
            IReadOnlyList<GraphPropertyDescriptor> nodeProperties,
            IProperty property
        )
        {
            if (graphProperties is not null
                && ContainsProperty(graphProperties, property))
            {
                return true;
            }

            return ContainsProperty(nodeProperties, property);
        }

        /// <summary>Tests borrowed key coordinates with the equality previously used by Enumerable.Contains.</summary>
        private static bool ContainsProperty(
            IReadOnlyList<GraphPropertyDescriptor> properties,
            IProperty property
        )
        {
            // WHY: Preserve default IProperty equality, ordered access and the first matching coordinate;
            // keep the scan indexed instead of capturing the supplied property in a query predicate.
            // Proof-role membership intentionally uses reference identity in its separate rule.
            // ReSharper disable once ForCanBeConvertedToForeach
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var index = 0; index < properties.Count; index++)
            {
                if (EqualityComparer<IProperty>.Default.Equals(properties[index].Metadata, property))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Protects mapped version and incarnation properties by their exact metadata identity.</summary>
        private static bool IsProofProperty(
            IReadOnlyList<GraphRoleDescriptor> roles,
            IProperty property
        )
        {
            // WHY: Inspect the existing ordered role list directly and stop at the first protected property.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var roleIndex = 0; roleIndex < roles.Count; roleIndex++)
            {
                var role = roles[roleIndex];

                if (role.Kind is not (GraphRoleKind.Version or GraphRoleKind.Incarnation))
                {
                    continue;
                }

                // WHY: Borrow role coordinates without creating an iterator or captured per-role predicate.
                // ReSharper disable once ForCanBeConvertedToForeach
                // ReSharper disable once LoopCanBeConvertedToQuery
                for (var propertyIndex = 0; propertyIndex < role.Properties.Count; propertyIndex++)
                {
                    if (ReferenceEquals(role.Properties[propertyIndex].Metadata, property))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>Updates and reads back the protected node under its existing version-change boundary.</summary>
        private ValueTask<MySqlGraphWriteProtection.ProtectedRow?> UpdateNodeAsync(
            MySqlGraphWriteProtection protection,
            MySqlGraphWriteProtection.ProtectedRow node,
            GraphMutationValues.Claims claims,
            bool hasIncidentOriginals,
            CancellationToken cancellationToken
        )
        {
            return MySqlGraphVersions
                .WithPrivateChangeAsync(
                    protection,
                    node,
                    async operationCancellationToken =>
                    {
                        var table = new MySqlGraphMutationTable(
                            node.Source.Metadata,
                            Binding.Context.GetService<ISqlGenerationHelper>());

                        var affected = await table
                            .UpdateAsync(
                                protection,
                                protection.LifecycleAddress(node),
                                claims.Values,
                                operationCancellationToken)
                            .ConfigureAwait(false);

                        if (affected != 1)
                        {
                            throw Invalid("Node data update did not affect exactly its actual protected physical row.");
                        }

                        if (!await claims
                            .MatchesAsync(protection, node, operationCancellationToken)
                            .ConfigureAwait(false))
                        {
                            throw Invalid("The actual stored node does not satisfy its updated mapped data.");
                        }

                        var after = await protection
                            .LifecycleNodeAsync(_request.Operation.KeyCarrier, false, operationCancellationToken)
                            .ConfigureAwait(false);

                        if (after is null
                            && hasIncidentOriginals)
                        {
                            throw new GraphMutationRejectedException(
                                GraphMutationRejectionReason.NodeHasEdges,
                                "Node data withdrawal cannot implicitly detach surviving incident originals.");
                        }

                        return after;
                    },
                    cancellationToken);
        }

        private List<GraphSourceDescriptor> DependencySources(
            GraphSourceDescriptor node
        )
        {
            List<GraphSourceDescriptor> result = [];

            // WHY: DependencySources appends Binding.Descriptor.HostReadProofs entries directly in their existing
            // traversal order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < Binding.Descriptor.HostReadProofs.Count; index++)
            {
                var proof = Binding.Descriptor.HostReadProofs[index];

                if (proof.Dependencies.All(dependency => !ReferenceEquals(dependency.Metadata, node.Metadata)))
                {
                    continue;
                }

                // WHY: DependencySources appends Binding.Descriptor.Sources entries directly in their existing
                // traversal order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var sourceIndex = 0; sourceIndex < Binding.Descriptor.Sources.Count; sourceIndex++)
                {
                    var source = Binding.Descriptor.Sources[sourceIndex];

                    if (source.Kind is GraphSourceKind.Edge
                        && proof.SourcePaths.Contains(
                            source.Path,
                            StringComparer.Ordinal)
                        && !result.Contains(source))
                    {
                        result.Add(source);
                    }
                }
            }

            return result;
        }

        private Task MergeAsync(
            List<MySqlGraphWriteProtection.ProtectedRow> target,
            IReadOnlyList<MySqlGraphWriteProtection.ProtectedRow> rows,
            CancellationToken cancellationToken
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            var stored = new HashSet<MySqlGraphStoredRowIdentity>(target.Select(Protection!.LifecycleStoredIdentity));

            // WHY: MergeAsync appends rows entries directly in their existing traversal order.
            // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
            for (var index = 0; index < rows.Count; index++)
            {
                if (stored.Add(Protection!.LifecycleStoredIdentity(rows[index])))
                {
                    target.Add(rows[index]);
                }
            }

            return Task.CompletedTask;
        }
    }
}
