namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofNormalPathTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Add_LateLoggerReplacement_CannotRemoveSelectedFaultObservationBeforeNativeSql(
        bool specificOriginal,
        bool beforeGraph
    )
    {
        // Arrange
        var options = new DbContextOptionsBuilder<NativeContext>();
        var guard = new NativeOpenGuard();
        IServiceCollection native = new ServiceCollection();
        native.AddEntityFrameworkDokaMySql();
        var original = native.Single(item => !item.IsKeyedService
                    && item.ServiceType == typeof(IRelationalCommandDiagnosticsLogger))
                .ImplementationType
            ?? throw new InvalidOperationException("The native logger descriptor has no implementation type.");

        if (beforeGraph)
        {
            Replace();
        }

        options.UseMySql(
            "Server=127.0.0.1;Database=Offline;UserID=offline;",
            MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
            provider => provider.UseGraphs());

        if (!beforeGraph)
        {
            Replace();
        }

        options.AddInterceptors(guard);
        using var context = new NativeContext(options.Options) { Configuration = ConfigureSelected };

        // Act
        var error = Record.Exception(() =>
        {
            // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            context.Add(
                new NativeNode
                {
                    GraphId = 101,
                    Id = 11,
                    Enabled = true,
                });

            // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            context.SaveChanges();
        });

        // Assert
        var rejected = Assert.IsType<InvalidOperationException>(error);

        Assert.Contains("selected Host-proof integration", rejected.Message, StringComparison.Ordinal);
        Assert.Equal(0, guard.Attempts);

        void Replace()
        {
            var core = options.Options.FindExtension<CoreOptionsExtension>() ?? new CoreOptionsExtension();
            ((IDbContextOptionsBuilderInfrastructure)options).AddOrUpdateExtension(
                core.WithReplacedService(
                    typeof(IRelationalCommandDiagnosticsLogger),
                    typeof(HostReplacementLogger),
                    specificOriginal
                        ? original
                        : null));
        }
    }
}
