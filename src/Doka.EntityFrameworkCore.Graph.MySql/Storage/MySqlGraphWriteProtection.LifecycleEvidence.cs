namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWriteProtection
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    /// <summary>Owns node-before observations, admitted birth certificates and their retained-state budget.</summary>
    /// <remarks>Physical rows and transaction locks stay with the operation; this owner never disposes them.</remarks>
    internal sealed class LifecycleEvidence
    {
        private readonly MySqlGraphWriteProtection _owner;
        private HashSet<NodeAbsence>? _absences;

        private HashSet<NodeSourceBaseline>? _baselines;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private Dictionary<object?[], NodeBirth>? _births;
        private Dictionary<GraphSourceDescriptor, NodeAbsence>? _missingNodes;
        private long _reservations;

        public LifecycleEvidence(
            MySqlGraphWriteProtection owner
        )
        {
            _owner = owner;
        }

        private void Validate()
        {
            _owner.Validate();

            // WHY: Only the operation-registered evidence participates in its cleanup and retained-state budget.
            if (!ReferenceEquals(_owner._lifecycle, this))
            {
                throw Invariant("Lifecycle evidence must belong to the operation's registered transition owner.");
            }
        }

        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        /// <summary>Captures the native before point and privately retains absence only after that read
        /// completes.</summary>
        internal async ValueTask<ProtectedRow?> CaptureBeforePointAsync(
            GraphSourceDescriptor source,
            IReadOnlyDictionary<IProperty, object?> address,
            CancellationToken cancellationToken
        )
        {
            Validate();
            var row = await _owner
                .CaptureHostPointAsync(source, address, before: true, cancellationToken)
                .ConfigureAwait(false);

            if (row is null)
            {
                _ = RecordAbsence(source, address);
            }

            return row;
        }

        /// <summary>Retains one genuine absent point for an exact frozen Host addition's known canonical key.</summary>
        internal async ValueTask<NodeAbsence?> ObserveAbsenceAsync(
            GraphSourceDescriptor source,
            GraphSourceKey key,
            CancellationToken cancellationToken
        )
        {
            Validate();

            if (!_owner._tables.ContainsKey(GraphAdjacencyTableRole.CompactNode))
            {
                return null;
            }

            if (source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode)
                || source.Key is not { } identity)
            {
                throw Invariant("A node-before point requires its actual declared canonical node source.");
            }

            if (!await _owner
                .AcceptLiteralsAsync(identity, key, cancellationToken)
                .ConfigureAwait(false))
            {
                return null;
            }

            var address = _owner.KeyValues(source, identity, key);
            var row = await _owner
                .CaptureHostPointAsync(source, address, true, cancellationToken)
                .ConfigureAwait(false);

            return row is null
                ? RecordAbsence(source, address)
                : null;
        }

        /// <summary>Captures a complete actual source baseline only when an admitted addition's key is
        /// unknown.</summary>
        internal async ValueTask<NodeSourceBaseline> ObserveSourceBaselineAsync(
            GraphSourceDescriptor source,
            CancellationToken cancellationToken
        )
        {
            Validate();

            if (source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode))
            {
                throw Invariant("A node birth baseline requires its actual declared source population.");
            }

            var rows = await _owner
                .LifecycleSourceAsync(source, cancellationToken)
                .ConfigureAwait(false);

            return RecordBaseline(source, rows);
        }

        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        /// <summary>Retains one captured before-absent address under this operation.</summary>
        private NodeAbsence RecordAbsence(
            GraphSourceDescriptor source,
            IReadOnlyDictionary<IProperty, object?> address
        )
        {
            Validate();
            _owner.Frame.Execution.Retain(1);
            _reservations++;
            var result = new NodeAbsence(
                this,
                source,
                address.ToDictionary(
                    pair => pair.Key,
                    pair => pair
                        .Key
                        .GetKeyValueComparer()
                        .Snapshot(pair.Value)));

            (_missingNodes ??= [])[source] = result;
            (_absences ??= new HashSet<NodeAbsence>(ReferenceEqualityComparer.Instance)).Add(result);

            return result;
        }

        /// <summary>Retains a complete observed source baseline when the admitted node's key is generated.</summary>
        private NodeSourceBaseline RecordBaseline(
            GraphSourceDescriptor source,
            IReadOnlyList<ProtectedRow> rows
        )
        {
            Validate();
            _owner.Frame.Execution.Retain(1);
            _reservations++;
            var result = new NodeSourceBaseline(this, source, rows.ToArray());
            (_baselines ??= new HashSet<NodeSourceBaseline>(ReferenceEqualityComparer.Instance)).Add(result);

            return result;
        }

        private void RequireCurrent(
            NodeBirth birth
        )
        {
            Validate();

            if (_births?.GetValueOrDefault(birth.Row.Values) is not { } actual
                || !ReferenceEquals(actual, birth)
                || !_owner.Frame.Boundary.HasQualifiedRollbackMarker)
            {
                throw Invariant("A compact node birth lost its actual protected transition owner.");
            }
        }

        /// <summary>Releases only retained certificates; captured physical rows remain owned by the
        /// operation.</summary>
        internal Exception? Release(
            Exception? failure
        )
        {
            failure = MySqlGraphMutationCleanup.Release(
                _owner.Frame.Boundary,
                _owner.Frame.Execution,
                _reservations,
                failure);

            _reservations = 0;
            _missingNodes?.Clear();
            _absences?.Clear();
            _baselines?.Clear();
            _births?.Clear();

            return failure;
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        /// <summary>Certifies current admission at the same genuine protected-before absent node address.</summary>
        internal async ValueTask<NodeBirth> RequireBirthAsync(
            ProtectedRow row,
            CancellationToken cancellationToken,
            NodeAbsence? absence = null,
            NodeSourceBaseline? baseline = null
        )
        {
            Validate();

            if (_births?.GetValueOrDefault(row.Values) is { } existing)
            {
                existing.RequireCurrent();

                return existing;
            }

            if (baseline is null)
            {
                absence ??= _missingNodes?.GetValueOrDefault(row.Source);
            }

            RequireBirthEvidence(row, absence, baseline);

            if (baseline is not null)
            {
                // WHY: These are actual stored before representatives, but user/native aliases still
                // require the existing native physical comparison before absence may authorize a birth.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < baseline.Rows.Count; index++)
                {
                    if (await _owner
                        .SamePhysicalAsync(baseline.Rows[index], row, cancellationToken)
                        .ConfigureAwait(false))
                    {
                        throw Invariant("An actual before-source member cannot authorize compact node birth.");
                    }
                }
            }

            var table = _owner.SourceWitnesses.ModelTable(row.Source.Metadata);
            List<MySqlGraphParameter> parameters = [];
            var predicate = $$"""
                {{
                    table.Match(absence?.Address ?? _owner.LifecycleAddress(row), parameters)
                }} AND {{
                    table.Match(_owner.LifecycleAddress(row), parameters)
                }}
                """;

            RelationalDataReader? reader = null;
            Exception? failure = null;

            try
            {
                reader = await MySqlGraphCommand
                    .ReadAsync(
                        _owner.Frame.Lease,
                        _owner.Frame.Execution,
                        $$"""SELECT 1 FROM {{table.Address}} WHERE {{predicate}} LOCK IN SHARE MODE""",
                        parameters,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (!await reader
                    .DbDataReader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    throw Invariant("The actual new node does not match its protected-before absent native address.");
                }

                _owner.Frame.Execution.AcquireTransition();

                if (await reader
                    .DbDataReader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    throw Invariant("A node birth address does not identify one actual physical principal.");
                }
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            failure = await MySqlGraphMutationCleanup
                .DisposeAsync(_owner.Frame.Boundary, reader, failure)
                .ConfigureAwait(false);

            GraphReadCleanup.Throw(failure);
            return RegisterBirth(row);
        }

        /// <summary>Requires the current transition and its own baseline or protected-before absent point.</summary>
        private void RequireBirthEvidence(
            ProtectedRow row,
            NodeAbsence? absence,
            NodeSourceBaseline? baseline
        )
        {
            if (!_owner._rows.Contains(row)
                || row.Source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode)
                || !_owner.Frame.Boundary.HasQualifiedRollbackMarker)
            {
                throw Invariant("Compact node birth requires this actual before-absent/current-present transition.");
            }

            if (baseline is not null)
            {
                if (!ReferenceEquals(baseline.Owner, this)
                    || !ReferenceEquals(baseline.Source, row.Source)
                    || _baselines?.Contains(baseline) is not true)
                {
                    throw Invariant("A node source baseline belongs to another actual source or native owner.");
                }
            }
            else if (absence is null
                || !ReferenceEquals(absence.Owner, this)
                || !ReferenceEquals(absence.Source, row.Source)
                || _absences?.Contains(absence) is not true)
            {
                throw Invariant("Compact node birth has no actual protected-before absent point.");
            }
        }

        private NodeBirth RegisterBirth(
            ProtectedRow row
        )
        {
            _owner.Frame.Execution.Retain(1);
            _reservations++;
            var result = new NodeBirth(this, row);
            (_births ??= new Dictionary<object?[], NodeBirth>(ReferenceEqualityComparer.Instance)).Add(
                row.Values,
                result);

            return result;
        }

        /// <summary>Retains only the actual source point drained before this owner's admitted Host effect.</summary>
        internal sealed class NodeAbsence
        {
            // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core
            // and ADO.NET exchange them as object.
            internal NodeAbsence(
                LifecycleEvidence owner,
                GraphSourceDescriptor source,
                IReadOnlyDictionary<IProperty, object?> address
            )
            {
                Owner = owner;
                Source = source;
                Address = address;
            }

            /// <summary>Gets the operation-owned registry that issued this captured absence.</summary>
            internal LifecycleEvidence Owner { get; }

            /// <summary>Gets the exact mapped node source whose point was absent before the Host effect.</summary>
            internal GraphSourceDescriptor Source { get; }

            // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
            // ADO.NET exchange them as object.
            /// <summary>Gets detached native-address coordinates captured before the admitted effect.</summary>
            internal IReadOnlyDictionary<IProperty, object?> Address { get; }
        }

        /// <summary>Retains the complete native-range-observed source predecessor for unknown-key additions.</summary>
        internal sealed class NodeSourceBaseline
        {
            internal NodeSourceBaseline(
                LifecycleEvidence owner,
                GraphSourceDescriptor source,
                IReadOnlyList<ProtectedRow> rows
            )
            {
                Owner = owner;
                Source = source;
                Rows = rows;
            }

            /// <summary>Gets the operation-owned registry that issued the source baseline.</summary>
            internal LifecycleEvidence Owner { get; }

            /// <summary>Gets the exact mapped node source whose complete before range was observed.</summary>
            internal GraphSourceDescriptor Source { get; }

            /// <summary>Gets borrowed before rows; physical-row disposal stays with the operation.</summary>
            internal IReadOnlyList<ProtectedRow> Rows { get; }
        }

        /// <summary>Allows allocation only for a birth retained by the operation's transition-evidence owner.</summary>
        internal sealed class NodeBirth
        {
            private readonly LifecycleEvidence _evidence;

            internal NodeBirth(
                LifecycleEvidence evidence,
                ProtectedRow row
            )
            {
                _evidence = evidence;
                Row = row;
            }

            /// <summary>Gets the native operation that owns the captured row and the admitted transition.</summary>
            internal MySqlGraphWriteProtection Owner => _evidence._owner;

            /// <summary>Gets the operation-owned current node row certified by this before-absent transition.</summary>
            internal ProtectedRow Row { get; }

            /// <summary>Rejects a stale, unregistered or rollback-unqualified transition certificate.</summary>
            internal void RequireCurrent() => _evidence.RequireCurrent(this);
        }
    }
}
