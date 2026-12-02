namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Selects only the fixed node filter dependency used by RV-08.</summary>
public enum WriterReadFilterProfile
{
    /// <summary>Uses only ordinary tenant and soft-delete named filters.</summary>
    Flat,

    /// <summary>Adds a named filter containing an independent Rules DbSet EXISTS.</summary>
    GlobalRules,

    /// <summary>Adds a named filter containing the real Rules navigation EXISTS.</summary>
    NavigationRules,
}
