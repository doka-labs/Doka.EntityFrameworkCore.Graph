namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostReadProofCompiledModelTests
{
    /// <summary>Retains private storage without read proofs, adjacency or generated Host values.</summary>
    [Theory]
    [InlineData("source")]
    [InlineData("instance-source")]
    [InlineData("instance")]
    [InlineData("both")]
    [InlineData("family")]
    [InlineData("fixed")]
    [InlineData("auxiliary")]
    [InlineData("host-check")]
    [InlineData("deep")]
    public async Task CompileAsync_StandalonePrivateGeneratedStorage_RetainsTheActualCompleteDocumentAndChecks(
        string mode
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var provider = fixture.Create(MappingDefinitions.ConfigureBasic);
        var policy = provider
            .GetService<IEnumerable<IGraphProviderModelPolicy>>()
            .Single();

        await using var ordinary = fixture.Create(model => ConfigureStandalonePrivate(
            model,
            mode,
            policy,

            // WHY: Model initialization invokes this configuration while its context and the outer provider are still
            // alive.
            // ReSharper disable once AccessToDisposedClosure
            provider.GetService<ITypeMappingSource>()));

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var access = StandalonePrivateAccess(mode);
        var expected = GraphModelMapping.Get(ordinary.Model, access);
        var design = ordinary.GetService<IDesignTimeModel>()
            .Model;

        var expectedChecks = ExpectedStorageChecks(expected, design);

        var files = Generate(ordinary, services);

        // Act
        var result = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var restored = fixture.Create(model: ReadModel(result.Load()));
        var actual = GraphModelMapping.Get(restored.Model, access);
        var scalarCarrier = mode is "instance-source" or "instance" or "family";
        var ddl = scalarCarrier
            ? ordinary.Database.GenerateCreateScript()
            : null;

        var migration = scalarCarrier
            ? ordinary
                .GetService<IMigrationsModelDiffer>()
                .GetDifferences(null, design.GetRelationalModel())
            : null;

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Null(expected.Adjacency);
        Assert.Empty(expected.HostReadProofs);
        Assert.False(GraphManifestCodeGenerator.HasNativeCreation(expected));
        Assert.NotNull(actual.StorageShape);
        Assert.Equal(expected.StorageShape, actual.StorageShape);
        Assert.Equal(GraphManifest.StorageFormat, actual.StorageShape.Format);

        if (mode is not ("fixed" or "auxiliary" or "deep"))
        {
            var code = actual
                .Sources
                .Single(source => source.Kind is GraphSourceKind.Edge)
                .Metadata
                .FindProperty(nameof(RetainedPrivateEdge.Code))!;

            Assert.Equal(
                "ALPHA",
                code.GetTypeMapping()
                    .Converter!.ConvertToProvider("alpha"));
        }

        AssertStorageChecks(expectedChecks, actual, actual.StorageShape.Document, restored.Model, mode);

        if (scalarCarrier)
        {
            AssertScalarCarrierStorage(actual, mode, ddl!, migration!);
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static Dictionary<string, string[]> ExpectedStorageChecks(
        GraphModelDescriptor expected,
        IModel design
    )
    {
        var names = expected
            .Sources
            .Where(source => source.PrivateProofs is not null)
            .Select(source => GraphConstraintReconciler.ProofEntityName(expected.Identity, source.Path))
            .Concat(
                expected.PrivateInstanceProofs is null
                    ? []
                    : new[] { GraphConstraintReconciler.ProofEntityName(expected.Identity, null) })
            .ToArray();

        return names.ToDictionary(
            name => name,
            name => design.FindEntityType(name)!
                .GetCheckConstraints()
                .Select(check => check.Sql)
                .Order(StringComparer.Ordinal)
                .ToArray(),
            StringComparer.Ordinal);
    }

    private static void AssertStorageChecks(
        Dictionary<string, string[]> expectedChecks,
        GraphModelDescriptor actual,
        string storageDocument,
        IModel restoredModel,
        string mode
    )
    {
        Assert.All(
            expectedChecks,
            entry =>
            {
                var captured = Assert.Single(actual.StorageChecks, check => check.EntityName == entry.Key);

                Assert.Equal(entry.Value, captured.Sql);
                Assert.Null(
                    restoredModel.FindEntityType(entry.Key)!.FindAnnotation(
                        RelationalAnnotationNames.CheckConstraints));
            });

        if (mode is not ("fixed" or "auxiliary" or "deep"))
        {
            Assert.Contains(expectedChecks, entry => entry.Value.Length > 0);
        }

        if (mode is "host-check")
        {
            Assert.Contains(actual.StorageChecks, check => check.Sql.Contains("`GraphAddress0` >= 0"));
            Assert.DoesNotContain(actual.StorageChecks, check => check.Sql.Contains("`Storage` >= 0"));
        }

        if (mode is "deep")
        {
            Assert.True(StorageDocumentDepth(storageDocument) > 64);
        }
    }

    private static void AssertScalarCarrierStorage(
        GraphModelDescriptor actual,
        string mode,
        string ddl,
        IReadOnlyList<MigrationOperation> migration
    )
    {
        var edge = actual.Sources.Single(source => source.Kind is GraphSourceKind.Edge);
        var literal = edge.Key!.Components.Single(component => component.Literal is not null);
        var carrier = GraphWorksetDescriptor.LiteralAnchor(actual, edge.Key, literal);
        List<string> tables =
        [
            "RetainedPrivateInstances",
            "RetainedPrivateNodes",
            "RetainedPrivateEdges",
            mode is "instance-source"
                ? "RetainedInstanceProofs"
                : "RetainedGlobalProofs",
        ];

        if (mode is "family")
        {
            tables.Add("RetainedOtherInstances");
        }

        Assert.NotNull(carrier);
        Assert.Equal(typeof(byte), carrier.ClrType);
        Assert.Equal(
            literal.NativeValue!.ColumnType,
            carrier.GetRelationalTypeMapping()
                .StoreType);

        var entity = Assert.IsType<IEntityType>(carrier.DeclaringType, exactMatch: false);

        Assert.Null(entity.GetTableName());
        Assert.Null(entity.GetViewName());
        Assert.Null(entity.FindPrimaryKey());
        Assert.Empty(entity.GetKeys());
        Assert.DoesNotContain(entity.Name, ddl, StringComparison.Ordinal);
        Assert.Equal(
            tables.Order(StringComparer.Ordinal),
            migration
                .OfType<CreateTableOperation>()
                .Select(operation => operation.Name)
                .Order(StringComparer.Ordinal));

        Assert.Equal(
            s_namesEndpointIntegrityValidGraphExistsReachableSourceExistsTargetExists,
            actual.Workset.Model.FindEntityType(actual.Workset.HeaderEntityName)!
                .GetProperties()
                .Select(property => property.Name)
                .Order(StringComparer.Ordinal));

        Assert.Equal(
            s_namesG0G1K0OperationIdSequence,
            actual.Workset.Model.FindEntityType(actual.Workset.NodeEntityName)!
                .GetProperties()
                .Select(property => property.Name)
                .Order(StringComparer.Ordinal));

        var address = actual.Workset.Model.FindEntityType(actual.Workset.AddressEntityName(edge.Metadata.Name))!;

        AssertLiteralAddress(edge, address);
    }

    private static void AssertLiteralAddress(
        GraphSourceDescriptor edge,
        IEntityType address
    )
    {
        var origins = new[]
        {
            (nameof(RetainedPrivateEdge.Storage), "L0"),
            (nameof(RetainedPrivateEdge.Code), "P0"),
            (nameof(RetainedPrivateEdge.From), "P1"),
            (nameof(RetainedPrivateEdge.GraphId), "P2"),
            (nameof(RetainedPrivateEdge.To), "P3"),
        };

        Assert.Equal(
            new[] { nameof(RetainedPrivateEdge.Storage) },
            edge.Metadata.FindPrimaryKey()!.Properties.Select(property => property.Name));

        Assert.Equal(
            s_namesL0ObservedInputMatch0ObservedInputMatch1P0P1P2P3Sequence,
            address
                .GetProperties()
                .Select(property => property.Name)
                .Order(StringComparer.Ordinal));

        foreach (var name in new[] { "ObservedInputMatch0", "ObservedInputMatch1" })
        {
            var flag = address.FindProperty(name)!;
            Assert.Equal(typeof(bool), flag.ClrType);
            Assert.False(flag.IsNullable);
            Assert.True(
                flag.FindAnnotation(GraphWorksetDescriptor.OperationalAnnotationName)
                    ?.Value is true);
        }

        foreach (var (originName, alias) in origins)
        {
            var origin = edge.Metadata.FindProperty(originName)!;
            var field = address.FindProperty(alias)!;
            var originalMapping = origin.GetRelationalTypeMapping();
            var fieldMapping = field.GetRelationalTypeMapping();

            Assert.Equal(origin.ClrType, field.ClrType);
            Assert.Equal(originalMapping.StoreType, fieldMapping.StoreType);
            Assert.True(
                GraphDeclarationMerge.Equivalent(
                    originalMapping.Converter?.ConvertToProviderExpression,
                    fieldMapping.Converter?.ConvertToProviderExpression));

            Assert.True(
                GraphDeclarationMerge.Equivalent(
                    originalMapping.Converter?.ConvertFromProviderExpression,
                    fieldMapping.Converter?.ConvertFromProviderExpression));
        }
    }
}
