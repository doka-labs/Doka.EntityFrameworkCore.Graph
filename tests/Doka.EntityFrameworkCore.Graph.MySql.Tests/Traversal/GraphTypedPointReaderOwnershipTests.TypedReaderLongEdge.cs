namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTypedPointReaderOwnershipTests
{
    /// <summary>Separates the typed-reader lifecycle controls from binary wire qualification.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TypedReaderLongEdge : INativeHostEntity
    {
        /// <summary>Records accidental Host entity construction during observation.</summary>
        public TypedReaderLongEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical long locator.</summary>
        public long Storage { get; set; }

        /// <summary>Gets or sets the original edge identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the graph population key.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the source node identity.</summary>
        public long From { get; set; }

        /// <summary>Gets or sets the target node identity.</summary>
        public long To { get; set; }

        /// <summary>Gets or sets the narrow declared cost.</summary>
        public long Cost { get; set; }
    }

    /// <summary>Maps one actual graph population.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TypedReaderInstance : INativeHostEntity
    {
        /// <summary>Records accidental Host entity construction during observation.</summary>
        public TypedReaderInstance()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the graph population key.</summary>
        public long Id { get; set; }
    }

    /// <summary>Maps actual endpoint identities.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TypedReaderNode : INativeHostEntity
    {
        /// <summary>Records accidental Host entity construction during observation.</summary>
        public TypedReaderNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the graph population key.</summary>
        public long GraphId { get; set; }
    }

    /// <summary>Retains a native binary locator separate from its graph edge identity.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TypedReaderEdge : INativeHostEntity
    {
        /// <summary>Records accidental Host entity construction during observation.</summary>
        public TypedReaderEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical locator.</summary>
        public byte[] Storage { get; set; } = [];

        /// <summary>Gets or sets the original edge identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the graph population key.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the source node identity.</summary>
        public long From { get; set; }

        /// <summary>Gets or sets the target node identity.</summary>
        public long To { get; set; }

        /// <summary>Gets or sets the narrow declared cost.</summary>
        public long Cost { get; set; }
    }
}
