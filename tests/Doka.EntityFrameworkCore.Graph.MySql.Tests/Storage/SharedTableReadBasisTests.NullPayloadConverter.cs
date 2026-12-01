namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class SharedTableReadBasisTests
{
    /// <summary>Keeps actual nullable-provider behavior visible in both ordinary and protected model reads.</summary>
    public sealed class NullPayloadConverter : ValueConverter<int?, int>
    {
        public NullPayloadConverter()
            : base(value => value ?? -1, value => Read(value)) { }

        /// <inheritdoc />
        public override bool ConvertsNulls => true;

        /// <summary>Uses the ordinary provider-default input while preserving an injected converter failure.</summary>
        public static int? Read(
            int value
        )
        {
            if (s_payloadReads.Value is { } counter)
            {
                counter.Calls++;
            }

            return s_conversionFailure.Value is { } failure
                ? throw failure
                : value + 17;
        }
    }

    /// <summary>Retains a different legitimate model decoder on the same actual shared native payload column.</summary>
    public sealed class PrincipalPayloadConverter : ValueConverter<int?, int>
    {
        public PrincipalPayloadConverter()
            : base(
                value => value ?? -1,
                value => Read(value)) { }

        /// <inheritdoc />
        public override bool ConvertsNulls => true;

        /// <summary>Records its own use without replacing the dependent property's original decoder.</summary>
        public static int? Read(
            int value
        )
        {
            if (s_payloadReads.Value is { } counter)
            {
                counter.Calls++;
            }

            return value + 117;
        }
    }

    /// <summary>Selects the actual shared root and native maintenance roles.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SharedGraph : GraphAccess<long, int, long>;

    /// <summary>Declares a different actual source over the same native rows.</summary>
    public sealed class AliasGraph : GraphAccess<long, int, long>;

    /// <summary>Owns the declared Host version and incarnation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Owner : INativeHostEntity
    {
        /// <summary>Records forbidden construction during protected observation.</summary>
        public Owner()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the graph coordinate.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the opaque version.</summary>
        public string Version { get; set; } = string.Empty;

        /// <summary>Gets or sets the nonreused incarnation.</summary>
        public long Incarnation { get; set; }
    }

    /// <summary>Supplies independent structural endpoints.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Node : INativeHostEntity
    {
        /// <summary>Records forbidden construction during protected observation.</summary>
        public Node()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the endpoint identity.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the graph coordinate.</summary>
        public long GraphId { get; set; }
    }

    /// <summary>Provides a required principal and genuine aliases for the optional dependent.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Principal : INativeHostEntity
    {
        /// <summary>Records forbidden construction during protected observation.</summary>
        public Principal()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the native collation-sensitive PK coordinate.</summary>
        public string Partition { get; set; } = string.Empty;

        /// <summary>Gets or sets the deliberately lossy decoded PK coordinate.</summary>
        public long Storage { get; set; }

        /// <summary>Gets or sets the graph coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the injective logical edge key.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the source endpoint.</summary>
        public int From { get; set; }

        /// <summary>Gets or sets the target endpoint.</summary>
        public int To { get; set; }

        /// <summary>Gets or sets the global-filter input.</summary>
        public bool Visible { get; set; }

        /// <summary>Gets or sets the source-filter input.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets the differently named shared physical payload.</summary>
        public int? Payload { get; set; }

        /// <summary>Gets or sets the real row-sharing navigation.</summary>
        public Detail? Detail { get; set; }
    }

    /// <summary>Consumes implicit required presence columns outside the explicit Graph role set.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Detail : INativeHostEntity
    {
        /// <summary>Records forbidden construction during protected observation.</summary>
        public Detail()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the complete native text PK coordinate.</summary>
        public string Partition { get; set; } = string.Empty;

        /// <summary>Gets or sets the deliberately lossy decoded PK coordinate.</summary>
        public long Storage { get; set; }

        /// <summary>Gets or sets the graph coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the injective logical edge key.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the source endpoint.</summary>
        public int From { get; set; }

        /// <summary>Gets or sets the target endpoint.</summary>
        public int To { get; set; }

        /// <summary>Gets or sets the global-filter input.</summary>
        public bool Visible { get; set; }

        /// <summary>Gets or sets the source-filter input.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets one implicit required non-PK presence input.</summary>
        public long Cost { get; set; }

        /// <summary>Gets or sets a required presence input with no Graph role.</summary>
        public int PresenceMarker { get; set; }

        /// <summary>Gets or sets the principal-shared nullable payload.</summary>
        public int? Payload { get; set; }

        /// <summary>Gets the actual independent predicate dependency.</summary>
        public ICollection<Rule> Rules { get; } = [];
    }

    /// <summary>Supplies an independent filtered table in the declared complete protected union.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Rule : INativeHostEntity
    {
        /// <summary>Records forbidden construction during protected observation.</summary>
        public Rule()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the independent physical key.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the protected graph coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the actual dependent FK text coordinate.</summary>
        public string Partition { get; set; } = string.Empty;

        /// <summary>Gets or sets the actual dependent FK numeric coordinate.</summary>
        public long Storage { get; set; }

        /// <summary>Gets or sets the source-predicate input.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets the dependency's own global-filter input.</summary>
        public bool Visible { get; set; }
    }
}
