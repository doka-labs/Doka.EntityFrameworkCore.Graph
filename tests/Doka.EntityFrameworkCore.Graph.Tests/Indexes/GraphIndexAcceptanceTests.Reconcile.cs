namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphIndexAcceptanceTests
{
    [Fact]
    public void Reconcile_Reconciliation_RemovesOnlyUnchangedGraphObjectsAndRetainsAdoptedRenamedAndChangedIndexes()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var model = new ModelBuilder(
            context
                .GetService<IConventionSetBuilder>()
                .CreateConventionSet());

        MappingDefinitions.ConfigureBasic(model);
        model
            .Entity<BasicNode>()
            .HasIndex(row => row.TenantId, "HostTenant")
            .HasDatabaseName("HostTenant");

        var policy = context
            .GetService<IEnumerable<IGraphProviderModelPolicy>>()
            .Single();

        var definition = GraphModelCompiler
            .Bind(
                (IConventionModel)model.Model,
                GraphDeclarationStore.Get(model.Model))
            .Single();

        var plan = GraphIndexPlanner.Plan(definition, policy);
        var nodeEntity = ((IConventionModel)model.Model).FindEntityType(typeof(BasicNode))!;
        plan = plan with
        {
            Indexes = plan
                .Indexes
                .Append(
                    new GraphIndexRequirement(
                        nodeEntity,
                        [nodeEntity.FindProperty("Rank")!],
                        [false],
                        false,
                        true,
                        "LifecycleControl"))
                .ToArray(),
        };

        GraphConstraintReconciler.Reconcile(plan);
        GraphIndexReconciler.Reconcile(plan);
        var ownership = GraphIndexOwnership.For((IConventionModel)model.Model);
        var owned = ownership
            .Indexes
            .Select(item => item.Index)
            .ToArray();

        var adopted = owned[0];
        var renamed = owned[1];
        var changed = owned[2];
        model
            .Entity(adopted.DeclaringEntityType.ClrType)
            .HasIndex(
                Names(adopted.Properties)

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray(),
                adopted.Name!);

        renamed.SetDatabaseName("HostRenamedGraphIndex");
        changed.SetAnnotation("Host:Retain", "required", fromDataAnnotation: true);
        var disposable = owned
            .Skip(3)
            .ToArray();

        // Act
        GraphIndexReconciler.Reconcile(plan with { Indexes = [] });
        GraphIndexReconciler.Reconcile(plan with { Indexes = [] });

        // Assert
        Assert.True(owned.Length >= 4);
        Assert.True(adopted.IsInModel);
        Assert.True(renamed.IsInModel);
        Assert.True(changed.IsInModel);
        Assert.Equal("HostRenamedGraphIndex", renamed.GetDatabaseName());
        Assert.Equal("required", changed.FindAnnotation("Host:Retain")!.Value);
        Assert.All(disposable, index => Assert.False(index.IsInModel));
        Assert.NotNull(
            model.Model
                .FindEntityType(typeof(BasicNode))!
                .FindIndex("HostTenant"));
    }
}
