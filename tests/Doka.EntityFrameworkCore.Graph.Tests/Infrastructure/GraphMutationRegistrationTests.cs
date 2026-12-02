namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Separates selected service descriptors from actual external EF-scoped mutation instances.</summary>
public sealed partial class GraphMutationRegistrationTests
{
    private static GraphOptionsExtension Extension(
        Type? mutationType
    )
    {
        var builder = new DbContextOptionsBuilder<MappingContext>();
        builder.UseMySql(
            "Server=127.0.0.1;Database=Offline;UserID=offline;",
            MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
            native => native.UseGraphs());

        return Select(builder.Options.FindExtension<GraphOptionsExtension>()!, mutationType);
    }

    private static GraphOptionsExtension Select(
        GraphOptionsExtension original,
        Type? mutationType
    ) => new(
        original.ProviderPolicyType,
        original.QueryDefaults,
        original.QueryLimits,
        original.QueryExecutorType,
        original.NativeConventionType,
        original.ReferenceProviderType,
        mutationType);

    /// <summary>
    /// Provides an unrelated closed type with matching provider text and no productive implementation.
    /// </summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class GenericExecutor<T> : RegistrationExecutor
    {
        /// <summary>Allows activation as an ordinary closed implementation-type descriptor.</summary>
        public GenericExecutor() { }
    }
}
