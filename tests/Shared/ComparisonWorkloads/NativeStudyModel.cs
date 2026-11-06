namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Supplies actual Host schema defaults for structural Graph-created originals in this study.</summary>
internal static class NativeStudyModel
{
    internal static void ConfigureScalar(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        ConfigureOriginalDefaults(model);
    }

    internal static void ConfigureOriginalDefaults(
        ModelBuilder model
    )
    {
        // WHY: Graph cannot invent values for required ordinary Host columns. These explicit Host
        // defaults make structural insertion valid without weakening the shared creation-value contract.
        model
            .Entity<NativeEdge>()
            .Property(edge => edge.TenantId)
            .HasDefaultValue(0L);

        model
            .Entity<NativeEdge>()
            .Property(edge => edge.Enabled)
            .HasDefaultValue(true);
    }
}
