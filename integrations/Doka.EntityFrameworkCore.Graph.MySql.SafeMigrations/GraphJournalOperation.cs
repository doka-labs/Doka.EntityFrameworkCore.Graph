namespace Doka.EntityFrameworkCore.Graph.MySql.SafeMigrations;

/// <summary>Describes a complete versioned MySQL or MariaDB journal in a generated migration.</summary>
/// <remarks>The operation accepts physical coordinates and ownership, never SQL.</remarks>
[PublicAPI]
public sealed class GraphJournalOperation : MigrationOperation
{
    /// <summary>Validates an immutable journal snapshot before planning any command.</summary>
    /// <param name="mapping">Graph's serialized version and nine physical identifiers.</param>
    /// <param name="owner">The stable graph definition identity.</param>
    /// <param name="remove">Whether the object group must be completely absent after deployment.</param>
    public GraphJournalOperation(
        string mapping,
        string owner,
        bool remove
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        Mapping = MySqlGraphJournalDefinition.Parse(mapping);
        Owner = owner;
        Remove = remove;

        // WHY: The owner and version must survive outside migration history. A matching trigger
        // name alone cannot authorize a drop. Identifiers exclude line breaks, so the split is unique.
        var bytes = new UTF8Encoding(false, true).GetBytes(mapping + "\n" + owner);
        Digest = Convert.ToHexStringLower(SHA256.HashData(bytes));
        Schema = new MySqlGraphJournalSchema(Mapping, Digest);
    }

    internal string Digest { get; }
    internal MySqlGraphJournalDefinition Mapping { get; }
    internal MySqlGraphJournalSchema Schema { get; }
    internal string Owner { get; }
    internal bool Remove { get; }
}
