namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphHostDomainProtection
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    private sealed partial class PreparedDomain
    {
        internal ValueTask<object?[]> ReadSnapshotAsync(
            MySqlGraphMutationScope frame,
            CancellationToken cancellationToken
        ) => ReadSnapshotAsync(frame, Request.Addresses, null, cancellationToken);

        internal async ValueTask<object?[]> ReadSnapshotAsync(
            MySqlGraphMutationScope frame,
            IReadOnlyList<SourceAddress> addresses,
            SnapshotHeader? capturedHeader,
            CancellationToken cancellationToken,
            IReadOnlyList<SnapshotAnchor>? anchors = null,
            MySqlGraphNativeProofGuard.CanonicalPrincipalProof? canonical = null
        )
        {
            var baseline = new object?[checked(3 + addresses.Count)];
            var header = capturedHeader;

            if (addresses.Any(address => GraphSourceScope.IsAuxiliary(address.Source.Kind)))
            {
                var observed = await ReadSnapshotAsync(
                        frame,
                        Array.Empty<SourceAddress>(),
                        header,
                        cancellationToken,
                        anchors)
                    .ConfigureAwait(false);

                baseline[0] = Snapshot(Version.Property, observed[0]);
                baseline[1] = Snapshot(Incarnation.Property, observed[1]);
                baseline[2] = true;
                header = new SnapshotHeader(baseline[0], baseline[1]);

                for (var index = 0; index < addresses.Count; index++)
                {
                    var address = addresses[index];
                    var chain = GraphSourceScope.Resolve(Request.Binding.Descriptor, address.Source);
                    baseline[index + 3] = await ReadParticipationAsync(
                            frame,
                            chain,
                            0,
                            () => AddressRoot(address, anchors),
                            true,
                            header.Value,
                            anchors,
                            cancellationToken,
                            address.NativeInputs)
                        .ConfigureAwait(false);
                }

                return baseline;
            }

            for (var offset = 0;; offset += MaximumSnapshotAddresses)
            {
                var count = Math.Min(MaximumSnapshotAddresses, addresses.Count - offset);
                var inputs = NativeBatch(frame, Request.Binding, addresses, offset, count);
                var values = await ReadValuesAsync(
                        frame,

                        // WHY: ReadValuesAsync prepares synchronously and fully materializes before
                        // these loop coordinates or the retained header can change.
                        () => BuildSnapshot(
                            addresses,

                            // WHY: ReadValuesAsync materializes this snapshot before the loop advances offset.
                            // ReSharper disable once AccessToModifiedClosure
                            offset,

                            // WHY: ReadValuesAsync materializes this snapshot before the loop changes count.
                            // ReSharper disable once AccessToModifiedClosure
                            count,

                            // WHY: ReadValuesAsync materializes this snapshot before the retained header can change.
                            // ReSharper disable once AccessToModifiedClosure
                            header,
                            anchors,
                            canonical),
                        inputs,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (offset == 0)
                {
                    baseline[0] = Snapshot(Version.Property, values[0]);
                    baseline[1] = Snapshot(Incarnation.Property, values[1]);
                    baseline[2] = true;
                    header ??= new SnapshotHeader(baseline[0], baseline[1]);
                }

                for (var index = 0; index < count; index++)
                {
                    baseline[3 + offset + index] = values[3 + index];
                }

                if (offset + count == addresses.Count)
                {
                    break;
                }
            }

            return baseline;
        }

        private IQueryable<object?[]> BuildSnapshot(
            IReadOnlyList<SourceAddress> addresses,
            int offset,
            int count,
            SnapshotHeader? header,
            IReadOnlyList<SnapshotAnchor>? anchors,
            MySqlGraphNativeProofGuard.CanonicalPrincipalProof? canonical
        )
        {
            var payload = new Expression[count];

            for (var index = 0; index < count; index++)
            {
                var address = addresses[offset + index];
                var root = canonical is null
                    ? AddressRoot(address, anchors)
                    : CanonicalPrincipalRoot(address, canonical, anchors);

                payload[index] = Expression.Convert(MySqlGraphSourceQuery.Any(root), typeof(object));
            }

            return BuildAnchored(payload, header, anchors);
        }

        private IQueryable<object?[]> BuildAnchored(
            Expression[] payload,
            SnapshotHeader? capturedHeader,
            IReadOnlyList<SnapshotAnchor>? anchors
        )
        {
            var root = Version.SnapshotRoot;
            var incarnationRoot = Incarnation.SnapshotRoot;

            if (capturedHeader is { } header)
            {
                root = HeaderRoot(Version, header.Version);
                incarnationRoot = HeaderRoot(Incarnation, header.Incarnation);
            }

            var row = Expression.Parameter(root.ElementType, "proofOwner");
            var incarnation = Expression.Parameter(incarnationRoot.ElementType, "incarnationOwner");
            var values = new Expression[3 + payload.Length];
            values[0] = Expression.Convert(MySqlGraphProjection.Property(row, Version.Property), typeof(object));
            values[1] = FirstValue(
                incarnationRoot,
                incarnation,
                MySqlGraphProjection.Property(incarnation, Incarnation.Property));

            var intact = MySqlGraphSourceQuery.Any(incarnationRoot);

            if (anchors is not null)
            {
                // WHY: BuildAnchored folds anchors operands into the native expression tree in their current order.
                // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
                for (var index = 0; index < anchors.Count; index++)
                {
                    var anchor = anchors[index];
                    intact = Expression.AndAlso(
                        intact,
                        Expression.AndAlso(
                            MySqlGraphSourceQuery.Any(HeaderRoot(anchor.Domain.Version, anchor.Header.Version)),
                            MySqlGraphSourceQuery.Any(
                                HeaderRoot(
                                    anchor.Domain.Incarnation,
                                    anchor.Header.Incarnation))));
                }
            }

            values[2] = Expression.Convert(intact, typeof(object));

            for (var index = 0; index < payload.Length; index++)
            {
                values[index + 3] = payload[index];
            }

            return MySqlGraphSourceQuery.Select<object?[]>(
                root,
                Expression.Lambda(Expression.NewArrayInit(typeof(object), values), row));
        }

        private static IQueryable HeaderRoot(
            MySqlGraphHostProofStore.Component component,
            object? value
        ) => MySqlGraphSourceQuery.Addresses(
            component.SnapshotRoot,
            [component.Property],
            [new MySqlGraphCandidate([Snapshot(component.Property, value)])]);

        private static Expression FirstValue(
            IQueryable root,
            ParameterExpression row,
            Expression value
        ) => MySqlGraphSourceQuery.First(root, Expression.Lambda(Expression.Convert(value, typeof(object)), row));
    }
}
