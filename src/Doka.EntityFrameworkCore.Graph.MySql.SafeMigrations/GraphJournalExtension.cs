namespace Doka.EntityFrameworkCore.Graph.MySql.SafeMigrations;

/// <summary>Shares a stateless journal handler across context rentals and generated migrations.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class GraphJournalExtension : ISafeMigrationExtension, IMySqlGraphJournalOperationFactory
{
    /// <summary>Creates the immutable handler resolved by the Graph provider.</summary>
    public GraphJournalExtension()
    {
        Info = new ExtensionInfo(this);
    }

    /// <inheritdoc />
    public DbContextOptionsExtensionInfo Info { get; }

    /// <inheritdoc />
    public void ApplyServices(
        IServiceCollection services
    )
    {
        // WHY: The handler belongs to the options, including when EF uses a caller-owned service provider.
        ArgumentNullException.ThrowIfNull(services);
    }

    /// <inheritdoc />
    public bool IsEnabled(
        IDbContextOptions options,
        IServiceProviderIsService services
    )
    {
        // WHY: A shared service provider can contain a runner for another context. The adapter's
        // actual options type is internal, so identify it through its public registration assembly.
        var adapter = typeof(MySqlSafeMigrationOptionsBuilderExtensions).Assembly;

        foreach (var extension in options.Extensions)
        {
            if (extension.GetType()
                    .Assembly
                != adapter)
            {
                continue;
            }

            if (!services.IsService(typeof(ISafeMigrationRunner)))
            {
                throw new InvalidOperationException(
                    "The current context requires MySQL SafeMigrations services in its internal service provider.");
            }

            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public void Validate(
        IDbContextOptions options
    ) => ArgumentNullException.ThrowIfNull(options);

    /// <inheritdoc />
    public MigrationOperation Create(
        MySqlGraphJournalDefinition mapping,
        string owner,
        bool remove
    ) => new GraphJournalOperation(mapping.Serialize(), owner, remove);

    /// <inheritdoc />
    public Type OperationType => typeof(GraphJournalOperation);

    /// <inheritdoc />
    public string ProviderName => MySqlGraphOperationQualification.ProviderName;

    /// <inheritdoc />
    public string ContractId => "Doka.Graph.MySqlJournal";

    /// <inheritdoc />
    public int Version => 1;

    /// <inheritdoc />
    public string GetObjectKey(
        MigrationOperation operation
    )
    {
        _ = RequireJournal(operation);

        // WHY: The two reserved table names are shared by all graphs in this database.
        // Reinstalling a different mapping must consume the preceding removal's projected state.
        return "doka_graph_capture";
    }

    /// <inheritdoc />
    public bool IsRemoval(
        MigrationOperation operation
    ) => RequireJournal(operation)
        .Remove;

    /// <inheritdoc />
    public string GenerateCode(
        MigrationOperation operation,
        string builderName
    )
    {
        var journal = RequireJournal(operation);
        var owner = Convert.ToBase64String(Encoding.UTF8.GetBytes(journal.Owner));
        var remove = journal.Remove
            ? "true"
            : "false";

        // WHY: The owner may contain quotes or non-ASCII text. Embed only its base64 representation.
        // The serialized mapping contains exclusively validated identifiers and fixed delimiters.
        return $$"""
            {{builderName}}.Operations.Add(
                new global::Doka.EntityFrameworkCore.Graph.MySql.SafeMigrations.GraphJournalOperation(
                    "{{journal.Mapping.Serialize()}}",
                    global::System.Text.Encoding.UTF8.GetString(global::System.Convert.FromBase64String("{{owner}}")),
                    {{remove}}));
            """;
    }

    /// <inheritdoc />
    public IReadOnlyList<string> GenerateCommands(
        MigrationOperation operation
    )
    {
        var journal = RequireJournal(operation);

        // WHY: The guarded executor checks the host prerequisites before issuing the first command.
        return journal.Remove
            ? journal.Schema.Remove
            : journal
                .Schema
                .Install
                .Skip(1)
                .ToArray();
    }

    /// <inheritdoc />
    public Task<SafeMigrationExtensionEvidence> InspectAsync(
        MigrationOperation operation,
        DbContext context,
        CancellationToken cancellationToken
    ) => GraphJournalEvidence.InspectAsync(RequireJournal(operation), context, cancellationToken);

    /// <inheritdoc />
    public Task ValidatePrerequisitesAsync(
        MigrationOperation operation,
        DbContext context,
        CancellationToken cancellationToken
    ) => GraphJournalEvidence.ValidateAsync(RequireJournal(operation), context, cancellationToken);

    private static GraphJournalOperation RequireJournal(
        MigrationOperation operation
    ) => operation as GraphJournalOperation
        ?? throw new NotSupportedException("The registered operation must be a typed Graph journal.");

    private sealed class ExtensionInfo : DbContextOptionsExtensionInfo
    {
        internal ExtensionInfo(
            GraphJournalExtension extension
        ) : base(extension) { }

        /// <inheritdoc />
        public override bool IsDatabaseProvider => false;

        /// <inheritdoc />
        public override string LogFragment => "GraphSafeMigrations ";

        /// <inheritdoc />
        public override int GetServiceProviderHashCode() => 0;

        /// <inheritdoc />
        public override bool ShouldUseSameServiceProvider(
            DbContextOptionsExtensionInfo other
        ) => other is ExtensionInfo;

        /// <inheritdoc />
        public override void PopulateDebugInfo(
            IDictionary<string, string> debugInfo
        ) => debugInfo["Graph:SafeMigrations"] = "1";
    }
}
