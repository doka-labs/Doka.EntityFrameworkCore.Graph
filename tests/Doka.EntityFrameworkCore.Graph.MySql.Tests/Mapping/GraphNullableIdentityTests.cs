namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Requires every graph identity role to use its non-nullable canonical key type.</summary>
public sealed class GraphNullableIdentityTests
{
    /// <summary>
    /// An edge whose graph scope and source endpoint are nullable cannot identify a graph element, so the model is
    /// rejected while it is built; the same model with required key types builds without opening a connection.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Binding_NullableIdentityRoles_AreRejectedWhileTheModelIsBuilt(
        bool nullable
    )
    {
        // Arrange
        using var context = CreateContext(nullable);

        // Act
        // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => GraphBinding.Create(
            context,
            nullable
                ? typeof(NullableGraph)
                : typeof(RequiredGraph)));

        // Assert
        if (nullable)
        {
            Assert.Equal(
                "The graph instance role differs from its canonical access-key type.",
                Assert.IsType<GraphMappingException>(failure)
                    .Message);
        }
        else
        {
            Assert.Null(failure);
            Assert.Equal(
                ConnectionState.Closed,
                context.Database.GetDbConnection()
                    .State);
        }
    }

    private static NativeContext CreateContext(
        bool nullable
    )
    {
        var options = new DbContextOptionsBuilder<NativeContext>()
            .UseMySql(
                "Server=127.0.0.1;Database=NullableIdentity;UserID=offline;",
                MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
                native => native.UseGraphs())
            .ReplaceService<IModelCacheKeyFactory, NativeModelCacheKeyFactory>()
            .AddInterceptors(new OfflineConnectionGuard())
            .Options;

        return new NativeContext(options)
        {
            Configuration = model =>
            {
                model
                    .Entity<IdentityScope>()
                    .ToTable("IdentityScopes")
                    .UseStorageEngine("InnoDB")
                    .HasKey(row => row.Id);

                model
                    .Entity<IdentityNode>()
                    .ToTable("IdentityNodes")
                    .UseStorageEngine("InnoDB")
                    .HasKey(row => row.Id);

                if (nullable)
                {
                    model
                        .Entity<NullableEdge>()
                        .ToTable("IdentityEdges")
                        .UseStorageEngine("InnoDB")
                        .HasKey(row => row.Id);

                    model.HasGraph<NullableGraph>(graph =>
                    {
                        Common(graph);
                        graph.Edges<NullableEdge>(source => source
                            .HasGraphKey(row => row.GraphId)
                            .HasSource(row => row.From)
                            .HasTarget(row => row.To));
                    });
                }
                else
                {
                    model
                        .Entity<RequiredEdge>()
                        .ToTable("IdentityEdges")
                        .UseStorageEngine("InnoDB")
                        .HasKey(row => row.Id);

                    model.HasGraph<RequiredGraph>(graph =>
                    {
                        Common(graph);
                        graph.Edges<RequiredEdge>(source => source
                            .HasGraphKey(row => row.GraphId)
                            .HasSource(row => row.From)
                            .HasTarget(row => row.To));
                    });
                }
            },
            EngineVersion = new Version(12, 3, 3),
        };
    }

    private static void Common<TGraph>(
        GraphModelBuilder<TGraph> graph
    )
        where TGraph : GraphAccess
    {
        graph
            .HasIdentity("nullable.identity")
            .IsDirected();

        graph.Instances<IdentityScope>(source => source.HasGraphKey(row => row.Id));
        graph.Nodes<IdentityNode>(source => source
            .HasGraphKey(row => row.GraphId)
            .HasNodeKey(row => row.Code));
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class NullableGraph : GraphAccess<long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RequiredGraph : GraphAccess<long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class IdentityScope
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class IdentityNode
    {
        public long Id { get; set; }
        public long GraphId { get; set; }
        public long Code { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class NullableEdge
    {
        public long Id { get; set; }
        public long? GraphId { get; set; }
        public long? From { get; set; }
        public long To { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RequiredEdge
    {
        public long Id { get; set; }
        public long GraphId { get; set; }
        public long From { get; set; }
        public long To { get; set; }
    }
}
