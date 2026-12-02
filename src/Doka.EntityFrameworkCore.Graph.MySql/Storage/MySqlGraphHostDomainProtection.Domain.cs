namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Defines and captures closed Host proof-domain operands, snapshots and current membership.</summary>
internal sealed partial class MySqlGraphHostDomainProtection
{
    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private readonly record struct SnapshotHeader(
        object? Version,
        object? Incarnation
    );

    private readonly record struct SnapshotAnchor(
        PreparedDomain Domain,
        SnapshotHeader Header
    );

    /// <summary>Identifies an actual declared domain and the finite participation addresses being consumed.</summary>
    internal sealed class DomainRequest
    {
        internal DomainRequest(
            GraphBinding binding,
            GraphHostReadProofDescriptor proof,
            GraphInstanceKey domainKey,
            IReadOnlyList<SourceAddress> addresses
        )
        {
            ArgumentNullException.ThrowIfNull(binding);
            ArgumentNullException.ThrowIfNull(proof);
            ArgumentNullException.ThrowIfNull(domainKey);
            ArgumentNullException.ThrowIfNull(addresses);
            Storage = MySqlGraphHostProofStore.Bind(binding, proof, domainKey);

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            Addresses = Array.AsReadOnly(addresses.ToArray());
            Validate();
        }

        internal MySqlGraphHostProofStore.Domain Storage { get; }
        internal GraphBinding Binding => Storage.Binding;
        internal GraphHostReadProofDescriptor Proof => Storage.Proof;
        internal GraphInstanceKey DomainKey => Storage.DomainKey;
        internal IReadOnlyList<SourceAddress> Addresses { get; }

        internal void Validate()
        {
            Binding.ValidateReferenceAddress();

            if (Binding.Descriptor.HostReadProofs.All(proof => !ReferenceEquals(proof, Proof))
                || !Proof.DomainKeyType.IsInstanceOfType(DomainKey.UntypedValue)
                || Proof.DomainKeyType != Binding.Descriptor.GraphKeyType)
            {
                throw new ArgumentException("The Host domain must use its actual definition, proof and typed key.");
            }

            // WHY: Validate checks Addresses in stored order and stops at the first invalid coordinate.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < Addresses.Count; index++)
            {
                var address = Addresses[index];
                ArgumentNullException.ThrowIfNull(address);

                if (Binding.Descriptor.Sources.All(source => !ReferenceEquals(source, address.Source))
                    || !Proof.SourcePaths.Contains(address.Source.Path, StringComparer.Ordinal))
                {
                    throw new ArgumentException("A consumed address is outside this proof's declared source coverage.");
                }
            }
        }
    }
}
