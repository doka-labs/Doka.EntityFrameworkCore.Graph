namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Preserves the complete object group for migration adapters that require a typed operation.</summary>
internal interface IMySqlGraphJournalOperationFactory : IDbContextOptionsExtension
{
    /// <summary>Checks the active context options before selecting guarded migration operations.</summary>
    bool IsEnabled(
        IDbContextOptions options,
        IServiceProviderIsService services
    );

    /// <summary>Creates one versioned operation for the declared owner without accepting arbitrary SQL.</summary>
    MigrationOperation Create(
        MySqlGraphJournalDefinition mapping,
        string owner,
        bool remove
    );
}
