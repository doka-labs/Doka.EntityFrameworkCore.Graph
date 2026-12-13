namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Names the physical tables and scalar coordinates of one opt-in MariaDB change journal.</summary>
/// <remarks>
/// Use one definition per database and the same mapping for migrations and runtime activation.
/// All names are unqualified ASCII identifiers. Journal storage and triggers belong exclusively to Graph.
/// </remarks>
[PublicAPI]
public sealed class MySqlGraphJournalDefinition
{
    private static readonly ConditionalWeakTable<DbContext, Activation> s_activations = new();

    /// <summary>Validates physical names and binds the migration and qualification statements together.</summary>
    /// <param name="instanceTable">The graph instance table.</param>
    /// <param name="instanceKey">The instance primary key.</param>
    /// <param name="nodeTable">The node table.</param>
    /// <param name="nodeScope">The node's instance key.</param>
    /// <param name="nodeKey">The node's local key.</param>
    /// <param name="edgeTable">The directed edge table.</param>
    /// <param name="edgeScope">The edge's instance key.</param>
    /// <param name="source">The edge's local source key.</param>
    /// <param name="target">The edge's local destination key.</param>
    /// <exception cref="ArgumentException">A name is invalid or aliases another role in the same scope.</exception>
    public MySqlGraphJournalDefinition(
        string instanceTable,
        string instanceKey,
        string nodeTable,
        string nodeScope,
        string nodeKey,
        string edgeTable,
        string edgeScope,
        string source,
        string target
    )
    {
        InstanceTable = Identifier(instanceTable);
        InstanceKey = Identifier(instanceKey);
        NodeTable = Identifier(nodeTable);
        NodeScope = Identifier(nodeScope);
        NodeKey = Identifier(nodeKey);
        EdgeTable = Identifier(edgeTable);
        EdgeScope = Identifier(edgeScope);
        Source = Identifier(source);
        Target = Identifier(target);

        RequireDistinct([instanceTable, nodeTable, edgeTable, "doka_graph_capture", "doka_graph_changes"]);
        RequireDistinct([nodeScope, nodeKey]);
        RequireDistinct([edgeScope, source, target]);

        var schema = new MySqlGraphJournalSchema(this);
        InstallSql = schema.Install;
        RemoveSql = schema.Remove;
        QualificationSql = MySqlGraphJournalCatalog.Qualification(this, schema.TriggerProof);
        // WHY: One catalog round trip returns the actual reverse index only for a complete installation.
        AccessSql = $"SELECT IF(({QualificationSql}) = 1, ({MySqlGraphJournalCatalog.ReverseIndexSql(this)}), NULL)";
    }

    internal string InstanceTable { get; }
    internal string InstanceKey { get; }
    internal string NodeTable { get; }
    internal string NodeScope { get; }
    internal string NodeKey { get; }
    internal string EdgeTable { get; }
    internal string EdgeScope { get; }
    internal string Source { get; }
    internal string Target { get; }
    internal IReadOnlyList<string> InstallSql { get; }
    internal IReadOnlyList<string> RemoveSql { get; }
    internal string QualificationSql { get; }
    internal string AccessSql { get; }

    internal void Enable(
        DbContext context
    ) => s_activations.AddOrUpdate(context, new Activation(context.ContextId, this));

    // WHY: A pooled context can have a new tenant and different options on its next lease.
    internal static MySqlGraphJournalDefinition? Find(
        DbContext context
    ) => s_activations.TryGetValue(context, out var activation) && activation.Lease == context.ContextId
        ? activation.Definition
        : null;

    private static string Identifier(
        string value,
        [CallerArgumentExpression(nameof(value))] string? parameter = null
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(value, parameter);

        // WHY: Names appear as both delimited identifiers and catalog literals. Exclude all quoting
        // and escape characters independent of the SQL mode in effect at installation or lookup.
        if (value.Length > 64 || value.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '_'))
        {
            throw new ArgumentException("Expected 1 to 64 ASCII letters, digits or underscores.", parameter);
        }

        return value;
    }

    private static void RequireDistinct(string[] names)
    {
        if (names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Length)
        {
            throw new ArgumentException("Journal roles must use distinct physical names.", nameof(names));
        }
    }

    private sealed class Activation
    {
        internal Activation(DbContextId lease, MySqlGraphJournalDefinition definition)
        {
            Lease = lease;
            Definition = definition;
        }

        internal DbContextId Lease { get; }
        internal MySqlGraphJournalDefinition Definition { get; }
    }
}
