namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphRegistrationAcceptanceTests
{
    private static GraphOptionsExtension NativeExtension()
    {
        var builder = new DbContextOptionsBuilder<MappingContext>();
        builder.UseMySql(
            "Server=127.0.0.1;Database=Offline;UserID=offline;",
            MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
            provider => provider.UseGraphs());

        return builder.Options.FindExtension<GraphOptionsExtension>()!;
    }

    private abstract class AbstractConventionPlugin : IConventionSetPlugin
    {
        public abstract ConventionSet ModifyConventions(
            ConventionSet conventionSet
        );
    }

    private sealed class ForeignConventionPlugin : IConventionSetPlugin
    {
        public ConventionSet ModifyConventions(
            ConventionSet conventionSet
        ) => conventionSet;
    }

    private sealed class CallbackFailure : Exception;

    private sealed class ForeignDatabaseProvider : IDatabaseProvider
    {
        public string Name => "Unrelated.Provider";
        public string Version => "1.0.0";

        public bool IsConfigured(
            IDbContextOptions options
        ) => true;
    }
}
