namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphInstalledObservedModelTests
{
    /// <summary>Snapshot, migration and compiled profiles retain the installed layout and default facts.</summary>
    [Theory]
    [InlineData("plain")]
    [InlineData("timestamp")]
    [InlineData("nullable-timestamp")]
    public async Task CompileAsync_SnapshotAndCompiledModels_PreserveInstalledStorageWithoutPrivateProofs(
        string mode
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model => Configure(model, true, mode));
        var expected = OfflineModelFixture.Descriptor<InstalledGraph>(ordinary);
        var design = ordinary.GetService<IDesignTimeModel>()
            .Model;

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var files = Generate(ordinary, services);
        var snapshotCode = services
            .GetRequiredService<IMigrationsCodeGeneratorSelector>()
            .Select("C#")
            .GenerateSnapshot("GraphAcceptance.InstalledObserved", typeof(MappingContext), "ObservedSnapshot", design);

        // Act
        var compiled = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var restored = fixture.Create(model: ReadModel(compiled.Load()));
        var actual = OfflineModelFixture.Descriptor<InstalledGraph>(restored);
        var snapshot = await compiler.CompileAsync(
            new Dictionary<string, string> { ["Snapshot.cs"] = snapshotCode },
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var snapshotType = snapshot
            .Load()
            .GetType("GraphAcceptance.InstalledObserved.ObservedSnapshot")!;

        var snapshotModel = ((ModelSnapshot)Activator.CreateInstance(snapshotType, nonPublic: true)!).Model;
        var initialized = ordinary
            .GetService<IModelRuntimeInitializer>()
            .Initialize(snapshotModel, designTime: true);

        var differences = ordinary
            .GetService<IMigrationsModelDiffer>()
            .GetDifferences(design.GetRelationalModel(), initialized.GetRelationalModel());

        var before = Installed(expected);
        var after = Installed(actual);

        // Assert
        Assert.True(compiled.ExitCode == 0, compiled.Output);
        Assert.True(snapshot.ExitCode == 0, snapshot.Output);
        Assert.Empty(differences);
        Assert.Equal(expected.StorageShape, actual.StorageShape);
        Assert.Equal(before.Owner.GetTableName(), after.Owner.GetTableName());
        Assert.Equal(before.Rows.GetTableName(), after.Rows.GetTableName());
        Assert.Equal(before.StoredFields.Select(FieldShape), after.StoredFields.Select(FieldShape));
        Assert.Equal(
            before
                .Rows
                .GetIndexes()
                .Select(IndexShape)
                .Order(StringComparer.Ordinal),
            after
                .Rows
                .GetIndexes()
                .Select(IndexShape)
                .Order(StringComparer.Ordinal));

        Assert.Equal(
            expected.NativeFacts!.Properties.Where(field => field.ExpectedStagingDefaultSql is not null),
            actual.NativeFacts!.Properties.Where(field => field.ExpectedStagingDefaultSql is not null));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
