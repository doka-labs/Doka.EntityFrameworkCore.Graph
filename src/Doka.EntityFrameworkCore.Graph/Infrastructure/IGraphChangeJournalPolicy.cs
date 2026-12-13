namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Publishes the provider's migration contract from the finalized physical coordinates.</summary>
internal interface IGraphChangeJournalPolicy
{
    /// <summary>Rejects unsupported declarations before a migration can install persistent objects.</summary>
    void ConfigureJournal(
        IMutableModel model,
        GraphModelDescriptor descriptor,
        bool requireMariaDb
    );
}
