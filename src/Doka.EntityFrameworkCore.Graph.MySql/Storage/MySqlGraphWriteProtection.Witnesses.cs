namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Defines scalar witness and original-address loans owned by one native protection operation.</summary>
internal sealed partial class MySqlGraphWriteProtection
{
    private sealed record ProofStorage(
        GraphPrivateProofSchema.Binding Binding,
        MySqlGraphPhysicalSource.Range Range,
        MySqlGraphNativeColumnFacts.ProtectedColumns Columns
    );

    /// <summary>Owns bounded captured-original expressions and borrows the caller's native parameters.</summary>
    internal sealed class StoredOriginalSql
    {
        private readonly MySqlGraphWriteProtection _owner;
        private readonly List<MySqlGraphParameter> _parameters;

        public StoredOriginalSql(
            MySqlGraphWriteProtection owner,
            MySqlGraphMutationTable originalTable,
            List<MySqlGraphParameter> parameters,
            IReadOnlyList<string> tables,
            IReadOnlyList<string> predicates,
            IReadOnlyList<string> from,
            IReadOnlyList<string> to
        )
        {
            _owner = owner;
            _parameters = parameters;
            OriginalTable = originalTable;
            Tables = tables;
            Predicates = predicates;
            From = from;
            To = to;
        }

        internal MySqlGraphMutationTable OriginalTable { get; }
        internal IReadOnlyList<string> Tables { get; }
        internal IReadOnlyList<string> Predicates { get; }
        internal IReadOnlyList<string> From { get; }
        internal IReadOnlyList<string> To { get; }

        /// <summary>Projects an unfiltered principal through the captured-value native literal renderer.</summary>
        internal IReadOnlyList<string> PrincipalParts(
            GraphKeyDescriptor key,
            MySqlGraphMutationTable table,
            string alias
        )
        {
            var result = new string[key.Components.Count];

            for (var index = 0; index < result.Length; index++)
            {
                var component = key.Components[index];
                result[index] = component.Property is { } property
                    ? table.Column(property.Metadata, alias)
                    : _owner.StoredParameter(component, component.Literal!.Value, _parameters);
            }

            return result;
        }
    }

    /// <summary>Owns only the temporary current principal snapshots for one stored original.</summary>
    internal sealed class OriginalEndpoints : IDisposable
    {
        private readonly MySqlGraphWriteProtection _owner;
        private ProtectedRow[]? _owned;

        internal OriginalEndpoints(
            MySqlGraphWriteProtection owner,
            ProtectedRow[] owned,
            ProtectedRow from,
            ProtectedRow to,
            EdgeKind kind,
            GraphArcSet arcs
        )
        {
            _owner = owner;
            _owned = owned;
            From = from;
            To = to;
            Kind = kind;
            Arcs = arcs;
        }

        /// <summary>Gets the actual original source principal, without request-oriented reversal.</summary>
        internal ProtectedRow From { get; }

        /// <summary>Gets the actual original target principal.</summary>
        internal ProtectedRow To { get; }

        /// <summary>Gets the stored structural kind through the qualified model's scalar value.</summary>
        internal EdgeKind Kind { get; }

        /// <summary>Gets the shared complete orientation set, with native self equality already applied.</summary>
        internal GraphArcSet Arcs { get; }

        /// <summary>Releases this producer's snapshots without touching independently owned witnesses.</summary>
        public void Dispose() => GraphReadCleanup.Throw(Release(null));

        /// <summary>Releases temporary captures while preserving a producer's existing primary failure.</summary>
        internal Exception? Release(
            Exception? failure
        )
        {
            if (_owned is not { } owned)
            {
                return failure;
            }

            _owned = null;

            return _owner.ReleaseEndpointRows(owned, failure);
        }
    }

    /// <summary>Owns actual addition structure and its already held native original address.</summary>
    internal sealed class CreationAddress
    {
        private readonly MySqlGraphWriteProtection _owner;
        private readonly GraphSourceDescriptor _source;

        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        internal CreationAddress(
            MySqlGraphWriteProtection owner,
            GraphSourceDescriptor source,
            OriginalAddress address,
            IReadOnlyDictionary<IProperty, object?> values,
            EdgeKind kind
        )
        {
            _owner = owner;
            _source = source;
            Address = address;
            Values = values;
            Kind = kind;
        }

        internal OriginalAddress Address { get; }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal IReadOnlyDictionary<IProperty, object?> Values { get; }
        internal EdgeKind Kind { get; }

        internal void Require(
            MySqlGraphWriteProtection owner,
            GraphSourceDescriptor source
        )
        {
            if (!ReferenceEquals(_owner, owner)
                || !ReferenceEquals(_source, source)
                || owner._originalAddresses is null
                || !owner._originalAddresses.TryGetValue(source, out var held)
                || !ReferenceEquals(held, Address))
            {
                throw new InvalidOperationException(
                    "The creation address belongs to another actual protected addition.");
            }

            owner.Validate();
        }
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    internal sealed record OriginalAddress(
        MySqlGraphMutationTable Table,
        IReadOnlyDictionary<IProperty, object?> Forward,
        IReadOnlyDictionary<IProperty, object?>? Reverse,
        MySqlGraphNativeProtectionRead.Prefix? Native
    );
}
