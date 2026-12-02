namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateProofLiteralDomainTests
{
    private static void Configure(
        ModelBuilder model,
        string charset,
        string collation
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model
            .HasCharSet(charset)
            .UseCollation(collation);

        model
            .Entity<DomainValue>()
            .ToTable("DomainTypeMappings")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<DomainValue>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<DomainValue>()
            .Property(row => row.Value)
            .HasMaxLength(512)
            .IsRequired();
    }

    /// <summary>Holds one arranged declared column domain and the native session that inspects it.</summary>
    private sealed record LiteralDomain(
        string Charset,
        string Collation,
        string SqlMode,
        NativeDatabase Database,
        NativeContext Context,
        IEntityType Entity,
        IProperty Property,
        MySqlGraphModelPolicy Policy,
        GraphNativePropertyFacts Facts,
        RelationalTypeMapping Mapping,
        ISqlGenerationHelper Helper,
        bool MariaDb,
        string[] Values
    )
    {
        internal int RejectedCode => MariaDb
            ? 4025
            : 3819;
    }

    private sealed record Observation(
        string Value,
        string Spelling,
        string Literal,
        string Candidate,
        string Catalog,
        bool Character,
        bool Expected,
        bool NativeCandidate,
        Exception? Failure,
        Exception? ProductFailure
    );

    /// <summary>Supplies the actual native mapping and declared column comparison domain.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class DomainValue
    {
        /// <summary>Gets or sets the physical fixture key.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the actual selected text value.</summary>
        public string Value { get; set; } = string.Empty;
    }
}
