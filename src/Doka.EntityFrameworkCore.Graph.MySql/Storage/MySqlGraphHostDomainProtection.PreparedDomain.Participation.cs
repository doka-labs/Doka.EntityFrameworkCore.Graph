namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphHostDomainProtection
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    private sealed partial class PreparedDomain
    {
        // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
        // async helper would allocate that helper's state machine on every suspending call.
        private async ValueTask<bool> ReadParticipationAsync(
            MySqlGraphMutationScope frame,
            IReadOnlyList<GraphSourceDescriptor> chain,
            int level,
            Func<IQueryable> rootFactory,
            bool physicalAddress,
            SnapshotHeader header,
            IReadOnlyList<SnapshotAnchor>? anchors,
            CancellationToken cancellationToken,
            MySqlGraphNativeReadDependency.RowInputs? nativeInputs = null
        )
        {
            var source = chain[level];
            RequireCovered(source, anchors);

            if (!GraphSourceScope.IsAuxiliary(source.Kind))
            {
                var values = await ReadValuesAsync(
                        frame,
                        () => BuildAnchored(
                            [
                                Expression.Convert(MySqlGraphSourceQuery.Any(rootFactory()), typeof(object)),
                            ],
                            header,
                            anchors),
                        nativeInputs,
                        cancellationToken)
                    .ConfigureAwait(false);

                frame.Execution.AcquireTransition();

                return values[3] is true;
            }

            // WHY: Only one ordinary parent candidate and one seek position survive recursion.
            // Current physical parent pages cannot stand in for an older ordinary RR population.
            frame.Execution.Retain(2);
            Exception? failure = null;
            var result = false;

            try
            {
                // WHY: A genuine complete native PK point needs no decoded seek position.
                // Scanned ordinary parents retain the existing strict decoded After cursor.
                var locator = physicalAddress && nativeInputs is not null
                    ? Array.Empty<IProperty>()
                    : MySqlGraphSourceQuery.Locator(source);

                var role = GraphSourceScope.OwnerRole(source);
                var ownerKey = role.KeyBinding ?? throw Invariant("An auxiliary owner key is absent.");
                object?[]? position = null;

                while (true)
                {
                    IQueryable<object?[]> PrepareChild()
                    {
                        var root = physicalAddress && nativeInputs is not null
                            ? rootFactory()

                            // WHY: ReadValuesAsync consumes this preparation before the awaited page
                            // completes; position changes only after that complete observation.
                            // ReSharper disable once AccessToModifiedClosure
                            : MySqlGraphWriterSourceQuery.After(rootFactory(), frame, source, position);

                        return BuildAnchored(ChildPayload(root, locator, ownerKey), header, anchors);
                    }

                    var values = await ReadValuesAsync(frame, PrepareChild, nativeInputs, cancellationToken)
                        .ConfigureAwait(false);

                    if (values[3] is not true)
                    {
                        break;
                    }

                    frame.Execution.AcquireTransition();
                    var next = ChildPosition(locator, values);
                    var owner = ChildOwner(ownerKey, values, 4 + locator.Count);
                    var parent = chain[level + 1];
                    result = await ReadParticipationAsync(
                            frame,
                            chain,
                            level + 1,
                            () => ParentRoot(parent, role, owner, anchors),
                            false,
                            header,
                            anchors,
                            cancellationToken,
                            nativeInputs)
                        .ConfigureAwait(false);

                    if (result || physicalAddress)
                    {
                        break;
                    }

                    position = next;
                }
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            failure = MySqlGraphMutationCleanup.Release(frame.Boundary, frame.Execution, 2, failure);
            GraphReadCleanup.Throw(failure);

            return result;
        }

        /// <summary>
        /// Projects participation, the first locator and the first owner key of one ordinary child page.
        /// </summary>
        private static Expression[] ChildPayload(
            IQueryable root,
            IReadOnlyList<IProperty> locator,
            GraphKeyDescriptor ownerKey
        )
        {
            var row = Expression.Parameter(root.ElementType, "ordinaryChild");
            var payload = new Expression[1 + locator.Count + ownerKey.Components.Count];
            payload[0] = Expression.Convert(MySqlGraphSourceQuery.Any(root), typeof(object));

            for (var index = 0; index < locator.Count; index++)
            {
                payload[index + 1] = FirstValue(
                    root,
                    row,
                    MySqlGraphProjection.Property(row, locator[index]));
            }

            for (var index = 0; index < ownerKey.Components.Count; index++)
            {
                payload[1 + locator.Count + index] = FirstValue(
                    root,
                    row,
                    MySqlGraphProjection.Component(ownerKey.Components[index], row));
            }

            return payload;
        }

        // WHY: Locator values carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
        // object.
        private static object?[] ChildPosition(
            IReadOnlyList<IProperty> locator,
            object?[] values
        )
        {
            var next = new object?[locator.Count];

            for (var index = 0; index < next.Length; index++)
            {
                next[index] = Snapshot(locator[index], values[4 + index]);
            }

            return next;
        }

        // WHY: Owner key components carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them
        // as object.
        private static object ChildOwner(
            GraphKeyDescriptor ownerKey,
            object?[] values,
            int offset
        )
        {
            var parts = new object?[ownerKey.Components.Count];

            for (var index = 0; index < parts.Length; index++)
            {
                parts[index] = values[offset + index];
            }

            return MySqlGraphProjection.Compose(ownerKey, parts);
        }

        private IQueryable AddressRoot(
            SourceAddress address,
            IReadOnlyList<SnapshotAnchor>? anchors
        )
        {
            RequireCovered(address.Source, anchors);
            var root = MySqlGraphSourceQuery.Root(Request.Binding.Context, address.Source.Metadata);
            root = address.NativeInputs is not null
                ? address.NativeRoot(Request.Binding, root)
                : MySqlGraphSourceQuery.Addresses(
                    root,
                    address.Locator,

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    [new MySqlGraphCandidate(address.Values.ToArray())]);

            return MySqlGraphSourceQuery.Root(root, address.Source, GraphOperand);
        }

        private IQueryable CanonicalPrincipalRoot(
            SourceAddress address,
            MySqlGraphNativeProofGuard.CanonicalPrincipalProof canonical,
            IReadOnlyList<SnapshotAnchor>? anchors
        )
        {
            canonical.ValidateCurrent(canonical.Frame, address.Source);
            RequireCovered(address.Source, anchors);

            if (!ReferenceEquals(Request.Binding, canonical.Binding)
                || !ReferenceEquals(address.Source, canonical.Source))
            {
                throw Invariant("The canonical principal address substituted its original binding or purpose.");
            }

            // WHY: Canonical navigation uses the real Host EF population. Node.WhereSource
            // controls Graph membership, while the original proof protects selected Host key facts.
            var root = MySqlGraphSourceQuery.Root(Request.Binding.Context, address.Source.Metadata);
            root = address.NativeRoot(Request.Binding, root);

            return MySqlGraphSourceQuery.ScopeOnly(root, address.Source, GraphOperand);
        }

        private IQueryable ParentRoot(
            GraphSourceDescriptor parent,
            GraphRoleDescriptor ownerRole,
            object owner,
            IReadOnlyList<SnapshotAnchor>? anchors
        )
        {
            RequireCovered(parent, anchors);
            var key = ownerRole.KeyBinding ?? throw Invariant("An auxiliary owner key is absent.");

            // WHY: Each command receives another detached key instance. A Host parameter
            // callback cannot mutate the retained ordinary owner or the next parent-page predicate.
            var parameter = GraphSourceKey.FromTracked(
                key.CanonicalType,
                MySqlGraphProjection.Compose(key, MySqlGraphProjection.Split(key, owner)));

            var root = MySqlGraphSourceQuery.Root(Request.Binding.Context, parent.Metadata);
            var row = Expression.Parameter(root.ElementType, "ordinaryParent");
            var predicate = MySqlGraphCanonicalIdentity.FeatureOwnerValue(
                Request.Binding.Descriptor,
                parent,
                row,
                ownerRole,
                parameter,
                PrincipalRoot);

            root = MySqlGraphSourceQuery.Where(root, Expression.Lambda(predicate, row));

            // WHY: A no-scope auxiliary root is already bounded by its complete typed owner.
            // Its membership is still contingent on every recursively resolved scoped parent.
            return MySqlGraphSourceQuery.Root(root, parent, GraphOperand);

            IQueryable PrincipalRoot(
                GraphSourceDescriptor source
            )
            {
                RequireCovered(source, anchors);

                if (GraphSourceScope.IsAuxiliary(source.Kind)
                    && source.GraphKey is null)
                {
                    throw Invariant("A selected principal cannot bypass an auxiliary owner scope.");
                }

                return MySqlGraphSourceQuery.Root(Request.Binding.Context, source, GraphOperand);
            }
        }

        private void RequireCovered(
            GraphSourceDescriptor source,
            IReadOnlyList<SnapshotAnchor>? anchors
        )
        {
            if (Request.Binding.Descriptor.Sources.All(candidate => !ReferenceEquals(candidate, source))
                || !(anchors?.Any(anchor => Covers(anchor.Domain.Request.Proof, source))
                    ?? Covers(Request.Proof, source)))
            {
                throw Invariant("An ordinary source is outside its explicitly protected header union.");
            }
        }
    }
}
