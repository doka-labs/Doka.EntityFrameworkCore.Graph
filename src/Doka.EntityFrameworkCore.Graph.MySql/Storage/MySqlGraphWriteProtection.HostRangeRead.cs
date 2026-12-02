namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWriteProtection
{
    /// <summary>Borrows only a genuine Host impact range, separately from complete point identities.</summary>
    internal sealed class HostRangeRead
    {
        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        internal HostRangeRead(
            MySqlGraphWriteProtection owner,
            GraphSourceDescriptor source,
            IReadOnlyDictionary<IProperty, object?> address,
            MySqlGraphNativeProtectionRead.Prefix? native,
            MySqlGraphNativeProofGuard.SourceRead? read
        )
        {
            if (owner._acquisitionKind is not AcquisitionKind.Host)
            {
                throw Invariant("A Host impact range requires its actual transition owner.");
            }

            Owner = owner;
            Source = source;
            Properties = address.Keys.ToArray();
            Values = address.Values.ToArray();
            NativeAddress = native;
            Read = read;
        }

        internal MySqlGraphWriteProtection Owner { get; }
        internal GraphSourceDescriptor Source { get; }

        internal IReadOnlyList<IProperty> Properties { get; }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal IReadOnlyList<object?> Values { get; }
        internal MySqlGraphNativeProofGuard.SourceRead? Read { get; }
        internal MySqlGraphNativeProtectionRead.Prefix? NativeAddress { get; }

        internal void ValidateCurrent(
            MySqlGraphMutationScope frame,
            GraphSourceDescriptor source
        )
        {
            Owner.ValidateSourceOperand(frame);

            if (!ReferenceEquals(Owner._hostRange, this)
                || !ReferenceEquals(Source, source)
                || (NativeAddress is null
                    && Read is null
                    && Owner.Descriptor.FixedInstanceKey is null))
            {
                throw Invariant("A Host impact range lost its actual native range or fixed-instance closure.");
            }

            if (NativeAddress is not null)
            {
                var table = Owner.SourceWitnesses.ModelTable(source.Metadata);
                NativeAddress.RequireCurrent(frame, table);
            }

            Read?.ValidateOwner(Owner);
        }
    }
}
