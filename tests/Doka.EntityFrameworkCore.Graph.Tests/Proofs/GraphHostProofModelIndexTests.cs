namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class GraphHostProofModelIndexTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly string[] s_namesGraphAddress0 = ["GraphAddress0"];
    private static readonly string[] s_namesGraphAddress0GraphAddress1 = ["GraphAddress0", "GraphAddress1"];

    [Fact]
    public void WithDirectCapture_RequestedDirect_CaptureAddsActualSourceAdmissionWithoutChangingTheModelIndex()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, "none"));
        var actualModel = context.Model;
        var ordinary = GraphModelMapping.GetHostProofIndex(actualModel);
        var definition = GraphModelMapping.Get(actualModel, typeof(SelectedGraph));

        // Act
        var capture = ordinary.WithDirectCapture(definition);
        var plan = GraphHostProofSavePlan.Create(GraphContextRental.Capture(context, actualModel), capture, [], []);

        // Assert
        Assert.Same(GraphHostProofModelIndex.Empty, ordinary);
        Assert.Same(ordinary, GraphModelMapping.GetHostProofIndex(actualModel));
        Assert.Same(capture, plan.Index);
        Assert.Same(definition, Assert.Single(capture.Definitions));
        Assert.NotEmpty(capture.Find(actualModel.FindEntityType(typeof(ProofEdge))!)!.AdjacencyBindings);
        Assert.Null(ordinary.Find(actualModel.FindEntityType(typeof(ProofEdge))!));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Create_RequestedDirect_CaptureRejectsForeignModelDespiteTheSharedEmptyIndex()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var first = fixture.Create(model => Configure(model, "none", payloadLength: 16));
        using var second = fixture.Create(model => Configure(model, "none", payloadLength: 128));
        var firstIndex = GraphModelMapping.GetHostProofIndex(first.Model);
        var secondIndex = GraphModelMapping.GetHostProofIndex(second.Model);
        var capture = firstIndex.WithDirectCapture(GraphModelMapping.Get(first.Model, typeof(SelectedGraph)));

        // Act
        var failure = Record.Exception(() => GraphHostProofSavePlan.Create(

            // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            GraphContextRental.Capture(
                second,

                // ReSharper disable once AccessToDisposedClosure
                second.Model),
            capture,
            [],
            []));

        // Assert
        Assert.NotSame(first.Model, second.Model);
        Assert.Same(firstIndex, secondIndex);
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GetHostProofIndex_AdjacencyWithoutOptionalProofs_SelectsTheActualHostWriterFootprint()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph.Adjacency(storage => storage.ToTables("HostAdj")));
        });

        // Act
        var index = GraphModelMapping.GetHostProofIndex(context.Model);

        // Assert
        Assert.False(index.IsEmpty);
        Assert.Equal(
            typeof(BasicGraph),
            Assert.Single(index.Definitions)
                .AccessType);

        Assert.NotNull(index.Find(context.Model.FindEntityType(typeof(BasicEdge))!));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("none")]
    [InlineData("host")]
    [InlineData("private")]
    public void GetHostProofIndex_OrdinaryIndex_DiscoversOnlyActualSelectedDefinitionsBeforeAnyTypedGraph(
        string mode
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, mode));
        var actualModel = context.Model;

        // Act
        var index = GraphModelMapping.GetHostProofIndex(actualModel);
        var again = GraphModelMapping.GetHostProofIndex(actualModel);

        // Assert
        Assert.Same(index, again);
        Assert.Equal(mode is "none", index.IsEmpty);
        Assert.Equal(
            mode is "none"
                ? 0
                : 1,
            index.Definitions.Count);

        Assert.DoesNotContain(index.Definitions, definition => definition.AccessType == typeof(UnselectedGraph));

        if (mode is not "none")
        {
            var definition = Assert.Single(index.Definitions);
            Assert.Equal(typeof(SelectedGraph), definition.AccessType);
            Assert.Equal(mode is "private", definition.PrivateInstanceProofs is not null);
            Assert.Contains(index.Entities, entity => entity.Metadata.ClrType == typeof(ProofNode));
            Assert.All(index.Entities, entity => Assert.Same(actualModel, entity.Metadata.Model));
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GetHostProofIndex_NoGraphModelAndUnselectedGraphModel_ShareTheEmptyForwardingIndex()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var plain = fixture.Create(model => model
            .Entity<UnrelatedEntity>()
            .HasKey(row => row.Id));

        using var unselected = fixture.Create(model => Configure(model, "none"));

        // Act
        var first = GraphModelMapping.GetHostProofIndex(plain.Model);
        var second = GraphModelMapping.GetHostProofIndex(unselected.Model);

        // Assert
        Assert.Same(GraphHostProofModelIndex.Empty, first);
        Assert.Same(first, second);
        Assert.Empty(first.Entities);
        Assert.Null(first.Find(unselected.Model.FindEntityType(typeof(ProofNode))!));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void ReadAccessTypes_PublishedInventoryAndSelectedFootprints_ExposeOnlyReadOnlyCollections()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, "host"));

        // Act
        var types = GraphCompiledModelBindings.ReadAccessTypes(context.Model);
        var index = GraphModelMapping.GetHostProofIndex(context.Model);
        var node = index.Find(context.Model.FindEntityType(typeof(ProofNode))!)!;

        // Assert
        Assert.Equal(
            new[] { typeof(SelectedGraph), typeof(UnselectedGraph) }.OrderBy(
                type => type.FullName,
                StringComparer.Ordinal),
            types.OrderBy(type => type.FullName, StringComparer.Ordinal));

        Assert.Throws<NotSupportedException>(() => ((IList<Type>)types)[0] = typeof(ForeignGraph));
        Assert.Throws<NotSupportedException>(() => ((IList<GraphModelDescriptor>)index.Definitions).Clear());
        Assert.Throws<NotSupportedException>(() => ((IList<GraphHostProofEntitySelection>)index.Entities).Clear());
        Assert.Throws<NotSupportedException>(() =>
            ((IList<GraphHostProofPropertySelection>)node.GeneratedOutputs).Clear());

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GetHostProofIndex_AnEntityWithTheSameClrTypeFromAnotherActualModel_IsNotAnIndexEntry()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var first = fixture.Create(model => Configure(model, "host", payloadLength: 16));
        using var second = fixture.Create(model => Configure(model, "host", payloadLength: 128));
        var foreign = second.Model.FindEntityType(typeof(ProofNode))!;

        // Act
        var index = GraphModelMapping.GetHostProofIndex(first.Model);
        var actual = index.Find(foreign);

        // Assert
        Assert.Null(actual);
        Assert.NotSame(first.Model, foreign.Model);
        Assert.NotNull(index.Find(first.Model.FindEntityType(typeof(ProofNode))!));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GetHostProofIndex_NonfixedPrivateInstanceProofs_UseTheCompletePublicGraphAddress()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, "private"));
        var model = context.Model;

        // Act
        var index = GraphModelMapping.GetHostProofIndex(model);
        var proof = model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "SelectedInstanceProofs");

        var graphAddress = proof.FindProperty("GraphAddress0")!;
        var instance = model.FindEntityType(typeof(ProofScope))!;

        // Assert
        Assert.Equal(
            typeof(SelectedGraph),
            Assert.Single(index.Definitions)
                .AccessType);

        Assert.Equal(s_namesGraphAddress0, proof.FindPrimaryKey()!.Properties.Select(property => property.Name));
        Assert.Equal(typeof(Guid), graphAddress.ClrType);
        Assert.Equal(
            instance.FindProperty(nameof(ProofScope.PublicId))!.GetRelationalTypeMapping()
                .StoreType,
            graphAddress.GetRelationalTypeMapping()
                .StoreType);

        Assert.NotEqual(instance.FindPrimaryKey()!.Properties[0].ClrType, graphAddress.ClrType);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Single_GlobalPrivateProofDomain_CoversEveryQualifiedInstanceLiteralBranch(
        bool reverse
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var baseline = fixture.Create(model => ConfigureSplitInstances(model, reverse, globalProof: false));
        using var context = fixture.Create(model => ConfigureSplitInstances(model, reverse, globalProof: true));

        // Act
        var control = GraphModelMapping
            .GetHostProofIndex(baseline.Model)
            .Definitions
            .Single();

        var definition = GraphModelMapping
            .GetHostProofIndex(context.Model)
            .Definitions
            .Single();

        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var global = design
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "SplitInstanceProofs");

        var local = design
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "SplitSourceAProofs");

        var globalSql = string.Join(
            " AND ",
            global
                .GetCheckConstraints()
                .Select(check => $$"""({{check.Sql}})"""));

        var localSql = string.Join(
            " AND ",
            local
                .GetCheckConstraints()
                .Select(check => $$"""({{check.Sql}})"""));

        // Assert
        Assert.Equal(2, control.Sources.Count(source => source.Kind is GraphSourceKind.Instance));
        Assert.Equal(
            new byte[] { 0, 1 },
            control
                .Sources
                .Where(source => source.Kind is GraphSourceKind.Instance)
                .Select(source => (byte)source.GraphKey!.Components[0].Literal!.Value!)
                .Order());

        Assert.Equal(2, definition.Sources.Count(source => source.Kind is GraphSourceKind.Instance));
        Assert.Equal(
            s_namesGraphAddress0GraphAddress1,
            global.FindPrimaryKey()!.Properties
                .Select(property => property.Name));

        Assert.Equal(
            new[] { typeof(byte), typeof(long) },
            global.FindPrimaryKey()!.Properties
                .Select(property => property.ClrType));

        Assert.Empty(global.GetForeignKeys());
        Assert.Equal(
            typeof(SplitScopeA),
            Assert.Single(local.GetForeignKeys())
                .PrincipalEntityType.ClrType);

        Assert.Contains("GraphAddress0", localSql, StringComparison.Ordinal);
        Assert.Contains(" = 0", localSql, StringComparison.Ordinal);
        Assert.DoesNotContain(" = 1", localSql, StringComparison.Ordinal);
        Assert.Null(design.FindEntityType(typeof(SplitScopeA))!.FindProperty("Kind"));
        Assert.Null(design.FindEntityType(typeof(SplitScopeB))!.FindProperty("Kind"));
        Assert.Contains("GraphAddress0", globalSql, StringComparison.Ordinal);
        Assert.Contains(" = 0", globalSql, StringComparison.Ordinal);
        Assert.Contains(" = 1", globalSql, StringComparison.Ordinal);
        Assert.Contains(" OR ", globalSql, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("duplicate", false)]
    [InlineData("duplicate", true)]
    [InlineData("allmapped", false)]
    [InlineData("allmapped", true)]
    [InlineData("correlated", false)]
    [InlineData("correlated", true)]
    [InlineData("mixed", false)]
    [InlineData("mixed", true)]
    public void GetService_FamilyPredicates_PreserveFullBranchesAndGenuineMappedAlternatives(
        string variant,
        bool reverse
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureFamilyVariant(model, variant, reverse));

        // Act
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var proof = design
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "SplitInstanceProofs");

        var checks = proof
            .GetCheckConstraints()
            .Select(check => check.Sql)
            .ToArray();

        var parts = checks
            .SelectMany(sql => sql.Split(" OR "))
            .ToArray();

        // Assert
        if (variant is "allmapped")
        {
            Assert.Empty(checks);
        }
        else
        {
            Assert.Single(checks);
            Assert.Equal(2, parts.Length);

            if (variant is "correlated")
            {
                Assert.Single(
                    parts,
                    part => part.Contains("`GraphAddress0` = 0", StringComparison.Ordinal)
                        && part.Contains("`GraphAddress1` = 1", StringComparison.Ordinal));

                Assert.Single(
                    parts,
                    part => part.Contains("`GraphAddress0` = 1", StringComparison.Ordinal)
                        && part.Contains("`GraphAddress1` = 0", StringComparison.Ordinal));
            }
            else if (variant is "mixed")
            {
                Assert.Single(
                    parts,
                    part => part.Contains("`GraphAddress0` = 0", StringComparison.Ordinal)
                        && !part.Contains("GraphAddress1", StringComparison.Ordinal));

                Assert.Single(
                    parts,
                    part => part.Contains("`GraphAddress1` = 0", StringComparison.Ordinal)
                        && !part.Contains("GraphAddress0", StringComparison.Ordinal));
            }
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FamilyChecks_FamilySql_IsStableAcrossSourceDeclarationOrder(
        bool correlated
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var first = fixture.Create(model => ConfigureFamilyVariant(
            model,
            correlated
                ? "correlated"
                : "branches",
            false));

        using var second = fixture.Create(model => ConfigureFamilyVariant(
            model,
            correlated
                ? "correlated"
                : "branches",
            true));

        // Act
        var left = FamilyChecks(first);
        var right = FamilyChecks(second);

        // Assert
        Assert.Equal(left, right);
        Assert.NotEmpty(left);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("varchar(16)", "varchar(64)", "varchar(64)", false)]
    [InlineData("varchar(64)", "varchar(16)", "varchar(64)", true)]
    [InlineData("varchar(64)", "varchar(16)", "varchar(64)", false)]
    [InlineData("char(8)", "char(16)", "varchar(16)", false)]
    [InlineData("char(8)", "char(16)", "varchar(16)", true)]
    [InlineData("char(16)", "char(16)", "char(16)", false)]
    public void FamilyAddress_NativeStringFamily_KeepsFullWidthCharsetCollationAndPadding(
        string firstType,
        string secondType,
        string expected,
        bool reverse
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureRepresentation<string>(
            model,
            firstType,
            secondType,
            secondType,
            reverse));

        // Act
        var property = FamilyAddress(context, 1);

        // Assert
        Assert.Equal(expected, property.GetColumnType());
        Assert.Equal("utf8mb4_unicode_ci", property.GetCollation());
        Assert.Equal(
            expected.StartsWith("char", StringComparison.Ordinal),
            property
                .GetColumnType()
                .StartsWith("char", StringComparison.Ordinal));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void FamilyAddress_NativeDecimalFamily_PreservesIntegerCapacityScaleAndUnsignedPosition(
        bool isUnsigned,
        bool reverse
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        var suffix = isUnsigned
            ? " unsigned"
            : "";

        using var context = fixture.Create(model => ConfigureRepresentation<decimal>(
            model,
            $$"""decimal(10,2){{suffix}}""",
            $$"""decimal(10,4){{suffix}}""",
            $$"""decimal(12,4){{suffix}}""",
            reverse));

        // Act
        var property = FamilyAddress(context, 1);

        // Assert
        Assert.Equal($$"""decimal(12,4){{suffix}}""", property.GetColumnType());
        Assert.Equal(12, property.GetPrecision());
        Assert.Equal(4, property.GetScale());
        Assert.DoesNotContain("unsigned(", property.GetColumnType(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GraphHostProofModelIndex_NativeDecimalFamily_ReportsTheConcreteUnrepresentable65DigitLimit()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureRepresentation<decimal>(
            model,
            "decimal(65,0)",
            "decimal(65,30)",
            "decimal(65,30)",
            false));

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => context.Model);

        // Assert
        var mapping = Assert.IsType<GraphMappingException>(failure);
        Assert.Equal(GraphMappingFailureReason.NativeFacetUnsupported, mapping.Reason);
        Assert.Contains("95", mapping.Message, StringComparison.Ordinal);
        Assert.Contains("65", mapping.Message, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FamilyAddress_DecimalFamiliesThatAlready_QualifyKeepNegativeValuesFromEverySignedMember(
        bool reverse
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureRepresentation<decimal>(
            model,
            "decimal(10,2) unsigned",
            "decimal(10,4)",
            "decimal(12,4)",
            reverse));

        // Act
        var property = FamilyAddress(context, 1);

        // Assert
        Assert.Equal("decimal(12,4)", property.GetColumnType());
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void FamilyAddress_NativeTemporalFamily_RetainsTheFinestAvailableFractionalPrecision()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureRepresentation<DateTime>(
            model,
            "datetime(3)",
            "datetime(6)",
            "datetime(6)",
            false));

        // Act
        var property = FamilyAddress(context, 1);

        // Assert
        Assert.Equal("datetime(6)", property.GetColumnType());
        Assert.Equal(6, property.GetPrecision());
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("varbinary(8)", "varbinary(16)", "varbinary(16)")]
    [InlineData("binary(8)", "binary(16)", "varbinary(16)")]
    [InlineData("binary(16)", "binary(16)", "binary(16)")]
    public void FamilyAddress_NativeBinaryFamily_PreservesOriginalBytesWithoutNewFixedWidthPadding(
        string first,
        string second,
        string expected
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureRepresentation<byte[]>(
            model,
            first,
            second,
            second,
            false));

        // Act
        var property = FamilyAddress(context, 1);

        // Assert
        Assert.Equal(expected, property.GetColumnType());
        Assert.Equal(16, property.GetMaxLength());
        Assert.Null(property.GetCollation());
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FamilyAddress_BitFamilies_PreserveTheFullNativeWidthThroughTheSharedFacetReader(
        bool reverse
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureRepresentation<ulong>(
            model,
            "bit(8)",
            "bit(16)",
            "bit(16)",
            reverse));

        // Act
        var property = FamilyAddress(context, 1);

        // Assert
        Assert.Equal("bit(16)", property.GetColumnType());
        Assert.Equal(16, property.GetMaxLength());
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("bit(1)", 1)]
    [InlineData("bit(64)", 64)]
    [InlineData("bit(0)", null)]
    [InlineData("bit(8) unsigned", null)]
    [InlineData("decimal(8,2)", null)]
    public void DeclaredSize_NativePositiveSingleFacetReader_KeepsItsClosedExistingGrammar(
        string storeType,
        int? expected
    )
    {
        // Arrange
        var actualType = storeType;

        // Act
        var actual = MySqlGraphIdentityFacts.DeclaredSize(actualType);

        // Assert
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("branches")]
    [InlineData("allmapped")]
    [InlineData("correlated")]
    [InlineData("mixed")]
    public async Task CompileAsync_GeneratedModels_PreserveTheCompleteSelectedInstanceFamily(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model => ConfigureFamilyVariant(model, variant, false));
        var expected = GraphModelMapping.GetHostProofIndex(ordinary.Model);
        var expectedManifest = GraphManifestCodeGenerator.Generate(expected.Definitions);
        using var compiler = new GraphCompilerDriver();
        var sources = Generate(ordinary, "GraphAcceptance.InstanceFamily");

        // Act
        var result = await compiler.CompileAsync(
            sources,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var compiled = ReadModel(result.Load());
        await using var context = fixture.Create(model: compiled);
        var actual = GraphModelMapping.GetHostProofIndex(context.Model);
        var manifest = GraphManifestCodeGenerator.Generate(actual.Definitions);

        // Assert
        Assert.Equal(0, result.ExitCode);
        Assert.Same(compiled, context.Model);
        Assert.Equal(expectedManifest, manifest);
        Assert.Equal(Facts(expected), Facts(actual));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void FamilyAddress_AConvertedFamily_KeepsItsModelProviderTypesAndCompleteNativeCapacity()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            ConfigureRepresentation<long>(model, "varchar(16)", "varchar(64)", "varchar(64)", false);
            model
                .Entity<RangeA<long>>()
                .Property(row => row.Id)
                .HasConversion<string>();

            model
                .Entity<RangeB<long>>()
                .Property(row => row.Id)
                .HasConversion<string>();

            model
                .Entity<RangeNode<long>>()
                .Property(row => row.GraphId)
                .HasConversion<string>();
        });

        // Act
        var property = FamilyAddress(context, 1);
        var converter = property.GetValueConverter();

        // Assert
        Assert.Equal(typeof(long), property.ClrType);
        Assert.NotNull(converter);
        Assert.Equal(typeof(long), converter.ModelClrType);
        Assert.Equal(typeof(string), converter.ProviderClrType);
        Assert.Equal("varchar(64)", property.GetColumnType());
        Assert.Equal("utf8mb4_unicode_ci", property.GetCollation());
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("enum('a','b')", "enum('b','c')", "enum('a','b','c')")]
    [InlineData("set('a','b')", "set('b','c')", "set('a','b','c')")]
    public void Get_GlobalProofs_PreserveExistingQualifiedFiniteStringDeclarationFamilies(
        string first,
        string second,
        string canonical
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var baseline = fixture.Create(model => ConfigureRepresentation<string>(
            model,
            first,
            second,
            canonical,
            false,
            globalProof: false));

        using var requested = fixture.Create(model => ConfigureRepresentation<string>(
            model,
            first,
            second,
            canonical,
            false));

        // Act
        var ordinary = GraphModelMapping.Get(baseline.Model, typeof(RangeGraph<string>));

        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => requested.Model);

        // Assert
        Assert.Equal(2, ordinary.Sources.Count(source => source.Kind is GraphSourceKind.Instance));
        Assert.Null(failure);
        Assert.Equal(
            first.StartsWith("set", StringComparison.Ordinal)
                ? "varchar(3)"
                : "varchar(1)",
            FamilyAddress(requested, 1)
                .GetColumnType());

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("enum('a','longer')", 6)]
    [InlineData("set('a','bc')", 4)]
    [InlineData("enum('O''Brien','x')", 7)]
    [InlineData("enum('a,b','x')", 3)]
    [InlineData("enum('',' ')", 0)]
    [InlineData("enum(\"a\",\"bc\")", 2)]
    [InlineData("enum('a' 'b','c')", 2)]
    [InlineData("enum('x\\\\y')", 4)]
    [InlineData("enum('a\\'b')", 3)]
    [InlineData("enum('x\\%')", 3)]
    [InlineData("enum('\U0001F600','a')", 1)]
    public void TryRead_FiniteTextCapacity_PreservesAllLegalLiteralInterpretations(
        string type,
        int expected
    )
    {
        // Arrange
        var source = type.AsSpan();

        // Act
        var parsed = MySqlGraphFiniteTextFacetReader.TryRead(
            source,
            out var facet);

        // Assert
        Assert.True(parsed);
        Assert.Equal(expected, facet.MaximumCharacters);
        Assert.Null(facet.DeclaredCharacterSet);
        Assert.Null(facet.DeclaredCollation);
    }

    [Theory]
    [InlineData("enum()")]
    [InlineData("enum('a',)")]
    [InlineData("enum('a)")]
    [InlineData("enum('a'); SELECT 1")]
    [InlineData("enum(CONCAT('a','b'))")]
    [InlineData("enum(_latin1'a')")]
    [InlineData("enum('a'/*ignored*/)")]
    [InlineData("set('a,b')")]
    [InlineData("enum('a') COLLATE utf8mb4_unicode_ci COLLATE utf8mb4_bin")]
    public void TryRead_FiniteTextReader_RejectsUnqualifiedWholeDeclarations(
        string type
    )
    {
        // Arrange
        var source = type.AsSpan();

        // Act
        var parsed = MySqlGraphFiniteTextFacetReader.TryRead(source, out _);

        // Assert
        Assert.False(parsed);
    }

    [Theory]
    [InlineData("ENUM ( 'a' , 'bb' ) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci", 2)]
    [InlineData("set('a','b') CHARSET='utf8mb4' COLLATE `utf8mb4_unicode_ci`", 3)]
    public void TryRead_FiniteTextReader_RetainsExplicitDomainTokens(
        string type,
        int expected
    )
    {
        // Arrange
        var source = type.AsSpan();

        // Act
        var parsed = MySqlGraphFiniteTextFacetReader.TryRead(
            source,
            out var facet);

        // Assert
        Assert.True(parsed);
        Assert.Equal(expected, facet.MaximumCharacters);
        Assert.Equal("utf8mb4", facet.DeclaredCharacterSet);
        Assert.Equal("utf8mb4_unicode_ci", facet.DeclaredCollation);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FamilyAddress_QuotedLabelCase_IsDataWhenFiniteDeclarationsDiffer(
        bool reverse
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureRepresentation<string>(
            model,
            "enum('a')",
            "enum('A')",
            "enum('a')",
            reverse));

        // Act
        var property = FamilyAddress(context, 1);

        // Assert
        Assert.Equal("varchar(1)", property.GetColumnType());
        Assert.Equal("utf8mb4_unicode_ci", property.GetCollation());
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("enum('a','b')", "enum('a','b')")]
    [InlineData("set('a','b')", "set('a','b')")]
    public void FamilyAddress_Exactly_EqualNativeFiniteDeclarationsKeepTheirExistingStorage(
        string first,
        string second
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureRepresentation<string>(
            model,
            first,
            second,
            first,
            false));

        // Act
        var property = FamilyAddress(context, 1);

        // Assert
        Assert.Equal(first, property.GetColumnType());
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FamilyAddress_ExplicitFiniteDomainAttributes_AreTheSameSourceAndDestinationAuthority(
        bool reverse
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        const string domain = " CHARACTER SET latin1 COLLATE latin1_bin";
        using var context = fixture.Create(model => ConfigureRepresentation<string>(
            model,
            $$"""enum('a'){{domain}}""",
            $$"""enum('A'){{domain}}""",
            $$"""enum('a'){{domain}}""",
            reverse));

        // Act
        var property = FamilyAddress(context, 1);
        var descriptor = GraphModelMapping.Get(context.Model, typeof(RangeGraph<string>));
        var sourceName = context.Model.FindEntityType(typeof(RangeA<string>))!.Name;
        var sourceFacts = descriptor.NativeFacts!
            .Properties
            .Where(fact => fact.PropertyName == "Id"
                && fact.EntityName == sourceName)
            .ToArray();

        // Assert
        Assert.Equal("varchar(1)", property.GetColumnType());
        Assert.Equal("latin1_bin", property.GetCollation());
        Assert.NotEmpty(sourceFacts);
        Assert.All(
            sourceFacts,
            fact =>
            {
                Assert.Equal("latin1_bin", fact.Collation);
                Assert.NotNull(fact.CharacterSet);
                Assert.Equal("latin1", fact.CharacterSet.Value);
            });

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("enum('a') CHARACTER SET utf8mb4", "enum('b') CHARACTER SET utf8mb4")]
    [InlineData("enum('a') COLLATE utf8mb4_bin", "enum('b') COLLATE utf8mb4_unicode_ci")]
    [InlineData("enum('a') CHARACTER SET binary COLLATE binary", "enum('b') CHARACTER SET binary COLLATE binary")]
    public void GraphHostProofModelIndex_UnqualifiedOrIncompatibleFiniteNativeDomains_FailBeforeIo(
        string first,
        string second
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureRepresentation<string>(
            model,
            first,
            second,
            first,
            false));

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => context.Model);

        // Assert
        Assert.Equal(
            GraphMappingFailureReason.NativeFacetUnsupported,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("enum('a')", "enum('A')", "enum('a')")]
    [InlineData("set('a','b')", "set('b','a')", "set('a','b')")]
    public async Task CompileAsync_GeneratedModels_KeepTheActualFiniteFamilyVarcharAndNativeDomain(
        string first,
        string second,
        string canonical
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model => ConfigureRepresentation<string>(
            model,
            first,
            second,
            canonical,
            false));

        var expected = GraphModelMapping.GetHostProofIndex(ordinary.Model);
        var expectedManifest = GraphManifestCodeGenerator.Generate(expected.Definitions);
        using var compiler = new GraphCompilerDriver();
        var sources = Generate(ordinary, "GraphAcceptance.FiniteFamily");

        // Act
        var result = await compiler.CompileAsync(
            sources,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var model = ReadModel(result.Load());
        await using var context = fixture.Create(model: model);
        var actual = GraphModelMapping.GetHostProofIndex(context.Model);
        var proof = model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "RepresentationProofs");

        // Assert
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(expectedManifest, GraphManifestCodeGenerator.Generate(actual.Definitions));
        Assert.Equal(Facts(expected), Facts(actual));
        Assert.Equal(
            first.StartsWith("set", StringComparison.Ordinal)
                ? "varchar(3)"
                : "varchar(1)",
            proof.FindProperty("GraphAddress1")!.GetColumnType());

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(300)]
    [InlineData(767)]
    public void FamilyAddress_FiniteCapacity_KeepsMariaDbValuesWithoutAnArtificial255CharacterCeiling(
        int count
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        var first = $$"""enum('{{new string('a', count)}}')""";
        using var context = fixture.Create(model => ConfigureRepresentation<string>(
            model,
            first,
            "enum('b')",
            first,
            false));

        // Act
        var property = FamilyAddress(context, 1);

        // Assert
        Assert.Equal($$"""varchar({{count.ToString(CultureInfo.InvariantCulture)}})""", property.GetColumnType());
        Assert.Equal(count, property.GetMaxLength());
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Get_CompleteFiniteTextKeys_KeepNativeIndexBudgetRejectionInsteadOfTruncating()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        var first = $$"""enum('{{new string('a', 768)}}')""";
        ProofBoundaryFact? captured = null;
        using var baseline = fixture.Create(model => ConfigureRepresentation<string>(
            model,
            first,
            "enum('b')",
            first,
            false,
            globalProof: false));

        using var requested = fixture.Create(
            model => ConfigureRepresentation<string>(
                model,
                first,
                "enum('b')",
                first,
                false),
            conventions: builder => builder.Conventions.Add(_ => new MappingFinalizingProbe(model =>
            {
                var proof = model
                    .GetEntityTypes()
                    .SingleOrDefault(entity =>
                        entity.GetTableName() == "RepresentationProofs");

                if (proof?.FindPrimaryKey() is { } key)
                {
                    var coordinate = proof.FindProperty("GraphAddress1")!;
                    captured = new ProofBoundaryFact(
                        key.GetName() ?? "(unnamed)",
                        key
                            .Properties
                            .Select(property => property.Name)

                            // WHY: Keep this eager materialization explicit instead of using a spread.
                            // ReSharper disable once UseCollectionExpression
                            .ToArray(),
                        key
                            .Properties
                            .Select(property => property.ClrType)

                            // WHY: Keep this eager materialization explicit instead of using a spread.
                            // ReSharper disable once UseCollectionExpression
                            .ToArray(),
                        coordinate.GetMaxLength(),
                        coordinate.GetColumnType());
                }
            })));

        // Act
        var accepted = GraphModelMapping.Get(baseline.Model, typeof(RangeGraph<string>));

        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => requested.Model);

        // Assert
        Assert.Equal(2, accepted.Sources.Count(source => source.Kind is GraphSourceKind.Instance));
        var native = Assert.IsType<InvalidOperationException>(failure);
        Assert.NotNull(captured);
        Assert.Equal(s_namesGraphAddress0GraphAddress1, captured.Properties);
        Assert.Equal([typeof(byte), typeof(string)], captured.Types);
        Assert.Equal(768, captured.Length);
        Assert.Equal("varchar(768)", captured.StoreType);
        Assert.StartsWith("DGPK_", captured.Name, StringComparison.Ordinal);
        Assert.Contains(captured.Name, native.Message, StringComparison.Ordinal);
        Assert.Contains("3073 bytes", native.Message, StringComparison.Ordinal);
        Assert.Contains("3072-byte index-key length", native.Message, StringComparison.Ordinal);
        Assert.NotNull(native.StackTrace);
        Assert.Contains(
            "Doka.EntityFrameworkCore.MySql.MySqlModelValidator",
            native.StackTrace,
            StringComparison.Ordinal);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("char(36)", true)]
    [InlineData("varchar(36)", true)]
    [InlineData("binary(16)", false)]
    [InlineData("uuid", false)]
    public void FamilyAddress_GuidFamilyCollations_FollowActualTextStorageInsteadOfTransportType(
        string storeType,
        bool text
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureRepresentation<Guid>(
            model,
            storeType,
            storeType,
            storeType,
            false));

        // Act
        var property = FamilyAddress(context, 1);
        var source = context.Model.FindEntityType(typeof(RangeA<Guid>))!.FindProperty("Id")!;
        var native = source.GetRelationalTypeMapping();

        // Assert
        Assert.Equal(typeof(Guid), property.ClrType);
        Assert.Equal(storeType, property.GetColumnType());
        Assert.Equal(
            text
                ? "utf8mb4_unicode_ci"
                : null,
            property.GetCollation());

        Assert.Equal(
            storeType is "binary(16)"
                ? typeof(Guid)
                : typeof(string),
            native.Converter?.ProviderClrType ?? native.ClrType);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void FamilyAddress_NativeCharacterProviderValues_RetainTheirActualTextCollationAndWidth()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureRepresentation<char>(
            model,
            "char(1)",
            "char(1)",
            "char(1)",
            false));

        // Act
        var property = FamilyAddress(context, 1);

        // Assert
        Assert.Equal(typeof(char), property.ClrType);
        Assert.Equal("char(1)", property.GetColumnType());
        Assert.Equal("utf8mb4_unicode_ci", property.GetCollation());
        Assert.Equal(1, property.GetMaxLength());
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OperationalFacts_NativeOperationalTransport_StaysSeparateFromLogicalPropertiesInGeneratedModels(
        bool installed
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = CreateChar36Context(fixture, installed);
        using var compiler = new GraphCompilerDriver();
        var sources = Generate(ordinary, "GraphAcceptance.NeutralOperations");

        // Act
        var before = OperationalFacts(ordinary.Model);
        var result = await compiler.CompileAsync(
            sources,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var model = ReadModel(result.Load());
        await using var context = CreateChar36Context(fixture, installed, model);
        var after = OperationalFacts(context.Model);

        // Assert
        Assert.Equal(0, result.ExitCode);
        Assert.NotEmpty(before);
        Assert.Equal(before, after);
        Assert.All(
            after,
            fact =>
            {
                Assert.Equal(typeof(Guid), fact.Logical);
                Assert.Equal(typeof(Guid), fact.PropertyProvider);
                Assert.Null(fact.PropertyConverter);
                Assert.Equal(typeof(string), fact.NativeProvider);
                Assert.Equal("char(36)", fact.StoreType);
            });

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static MappingContext CreateChar36Context(
        OfflineModelFixture fixture,
        bool installed,
        IModel? model = null
    )
    {
        var options = new DbContextOptionsBuilder<MappingContext>();
        options
            .UseMySql(
                "Server=127.0.0.1;Database=GraphAcceptance;UserID=offline;",
                MySqlServerVersion.MariaDb(new Version(11, 8, 0)),
                provider => provider
                    .DefaultGuidFormat(MySqlGuidFormat.Char36)
                    .UseGraphs())
            .AddInterceptors(fixture.Guard)
            .ReplaceService<IModelCacheKeyFactory, MappingModelCacheKeyFactory>();

        if (model is not null)
        {
            options.UseModel(model);
        }

        return new MappingContext(options.Options)
        {
            Configuration = builder =>
            {
                ConfigureSplitInstances(builder, false, globalProof: true);

                if (installed)
                {
                    builder.HasGraph<SplitGraph>(graph => graph.UseInstalledWorksets("NeutralWork"));
                }
            },
        };
    }

    private static OperationalFact[] OperationalFacts(
        IModel model
    )
    {
        var descriptor = GraphModelMapping.Get(model, typeof(SplitGraph));
        descriptor.Workset.Validate(descriptor.Sources);

        return descriptor
            .Workset
            .Entities
            .SelectMany(entity => entity.GetProperties())
            .Where(property => property.ClrType == typeof(Guid)
                && property.FindAnnotation(GraphWorksetDescriptor.OperationalAnnotationName)
                    ?.Value is true)
            .OrderBy(property => property.DeclaringType.Name, StringComparer.Ordinal)
            .ThenBy(property => property.Name, StringComparer.Ordinal)
            .Select(property => new OperationalFact(
                property.ClrType,
                property.GetProviderClrType(),
                property.GetValueConverter()
                    ?.ProviderClrType,
                property.GetTypeMapping()
                    .Converter?.ProviderClrType,
                property.GetRelationalTypeMapping()
                    .StoreType))

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    private static string[] FamilyChecks(
        MappingContext context
    ) => context
        .GetService<IDesignTimeModel>()
        .Model
        .GetEntityTypes()
        .Single(entity => entity.GetTableName() == "SplitInstanceProofs")
        .GetCheckConstraints()
        .Select(check => check.Sql)
        .Order(StringComparer.Ordinal)

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static IProperty FamilyAddress(
        MappingContext context,
        int index
    ) => context
        .GetService<IDesignTimeModel>()
        .Model
        .GetEntityTypes()
        .Single(entity => entity.GetTableName() == "RepresentationProofs")
        .FindProperty("GraphAddress" + index.ToString(CultureInfo.InvariantCulture))!;

    [Fact]
    public void GetHostProofIndex_ActualGeneratedAddresses_IncludeIndependentPhysicalNodeKeysAndPropagatedEndpointFKs()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, "host"));
        var model = context.Model;
        var nodeType = model.FindEntityType(typeof(ProofNode))!;
        var edgeType = model.FindEntityType(typeof(ProofEdge))!;

        // Act
        var index = GraphModelMapping.GetHostProofIndex(model);
        var node = index.Find(nodeType)!;
        var edge = index.Find(edgeType)!;
        var descriptor = index.Definitions.Single();

        // Assert
        var physical = Assert.Single(
            node.GeneratedOutputs,
            output => output.Metadata.Name == nameof(ProofNode.StorageId));

        Assert.Same(nodeType.FindPrimaryKey()!.Properties[0], physical.Metadata);
        Assert.True(physical.OutputRoles.HasFlag(GraphHostProofAddressRole.Physical));
        Assert.DoesNotContain(node.GeneratedOutputs, output => output.Metadata.Name == nameof(ProofNode.PublicId));
        Assert.DoesNotContain(
            node.Properties,
            property => property.Metadata.Name == nameof(ProofNode.UnrelatedComputed));

        Assert.All(
            new[] { nameof(ProofEdge.FromStorageId), nameof(ProofEdge.ToStorageId) },
            name =>
            {
                var output = Assert.Single(edge.GeneratedOutputs, candidate => candidate.Metadata.Name == name);
                Assert.Equal(ValueGenerated.Never, output.Metadata.ValueGenerated);
                Assert.True(output.OutputRoles.HasFlag(GraphHostProofAddressRole.ForeignKey));
            });

        var logical = Assert.Single(
            edge.GeneratedOutputs,
            output => output.Metadata.Name == nameof(ProofEdge.LogicalId));

        Assert.True(logical.OutputRoles.HasFlag(GraphHostProofAddressRole.Logical));
        var source = descriptor.Sources.Single(item => item.Kind is GraphSourceKind.Edge);
        Assert.Equal(
            GraphCreationValueSource.StructuralRole,
            source.CreationProperties.Single(item => item.Property.Name == nameof(ProofEdge.LogicalId))
                .ValueSource);

        Assert.Contains(
            descriptor.NativeFacts!.Properties,
            property => property.EntityName == nodeType.Name
                && property.PropertyName == nameof(ProofNode.StorageId));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GetHostProofIndex_PhysicalLocatorFactSelection_CoversNodesHostNodesAndInstances(
        bool hostNodes
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, "host", hostNodes: hostNodes));
        var actual = context.Model;

        // Act
        var index = GraphModelMapping.GetHostProofIndex(actual);
        var definition = index.Definitions.Single();
        var selected = GraphModelFactSelection.SelectedProperties(definition);

        // Assert
        Assert.Contains(
            definition.Sources,
            source => source.Kind
                == (hostNodes
                    ? GraphSourceKind.HostNode
                    : GraphSourceKind.Node));

        Assert.All(
            new[] { typeof(ProofScope), typeof(ProofNode), typeof(ProofEdge) },
            type =>
            {
                var property = actual.FindEntityType(type)!.FindProperty("StorageId")!;
                Assert.Contains(property, selected);
                Assert.Contains(
                    definition.NativeFacts!.Properties,
                    fact => fact.EntityName == property.DeclaringType.Name
                        && fact.PropertyName == property.Name);
            });

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GetHostProofIndex_MutableSnapshotsAndSharedColumnAliases_UseTheActualEntryProperty()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, "host", shared: true));
        var model = context.Model;
        byte[] value = [3, 7];

        // Act
        var index = GraphModelMapping.GetHostProofIndex(model);
        var node = index.Find(model.FindEntityType(typeof(ProofNode))!)!;
        var alias = index.Find(model.FindEntityType(typeof(ProofDetails))!)!;
        var original = node.Properties.Single(property => property.Metadata.Name == nameof(ProofNode.Version));
        var shared = alias.Properties.Single(property => property.Metadata.Name == nameof(ProofDetails.SharedVersion));
        var snapshot = (byte[])shared.SnapshotComparer.Snapshot(value);
        value[0] = 99;

        // Assert
        Assert.Same(
            model.FindEntityType(typeof(ProofDetails))!.FindProperty(nameof(ProofDetails.SharedVersion)),
            shared.Metadata);

        Assert.Same(shared.Metadata.GetValueComparer(), shared.SnapshotComparer);
        Assert.NotSame(original.Metadata, shared.Metadata);
        Assert.NotSame(value, snapshot);
        Assert.Equal(new byte[] { 3, 7 }, snapshot);
        Assert.True(shared.OutputRoles.HasFlag(GraphHostProofAddressRole.Proof));
        Assert.DoesNotContain(alias.Properties, property => property.Metadata.Name == nameof(ProofDetails.Unrelated));
        Assert.Single(alias.Definitions);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GetHostProofIndex_UnconsumedHostPayloadFacets_DoNotChangeTheSelectedManifest()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var first = fixture.Create(model => Configure(model, "host", payloadLength: 16));
        using var second = fixture.Create(model => Configure(model, "host", payloadLength: 128));

        // Act
        var left = GraphModelMapping.GetHostProofIndex(first.Model);
        var right = GraphModelMapping.GetHostProofIndex(second.Model);
        var firstManifest = GraphManifestCodeGenerator.Generate(left.Definitions);
        var secondManifest = GraphManifestCodeGenerator.Generate(right.Definitions);

        // Assert
        Assert.Equal(firstManifest, secondManifest);
        Assert.Equal(Facts(left), Facts(right));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GetHostProofIndex_NewlyConsumedNodePhysicalLocator_RejectsContextCapturedConvertersWithoutEvaluation()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var captured = fixture.Create();
        var probe = new MappingCaptureProbe(captured);
        using var context = fixture.Create(model =>
        {
            Configure(model, "host");
            model
                .Entity<ProofNode>()
                .Property(row => row.StorageId)
                .HasConversion(
                    new ValueConverter<long, long>(value => value + probe.Context.TenantId, value => value));
        });

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => GraphModelMapping.GetHostProofIndex(context.Model));

        // Assert
        Assert.Equal(
            GraphMappingFailureReason.ContextCapture,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);

        Assert.Equal(0, probe.GetterCalls);
        Assert.Equal(0, probe.SnapshotCalls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("none")]
    [InlineData("host")]
    [InlineData("private")]
    public async Task CompileAsync_ActualGenerated_UseModelDiscoversTheSameIndexBeforeAnyTypedGraph(
        string mode
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model => Configure(model, mode));
        var expected = GraphModelMapping.GetHostProofIndex(ordinary.Model);
        using var compiler = new GraphCompilerDriver();
        var sources = Generate(ordinary, "GraphAcceptance.ProofIndex");

        // Act
        var result = await compiler.CompileAsync(
            sources,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var model = ReadModel(result.Load());
        await using var context = fixture.Create(model: model);
        var actual = GraphModelMapping.GetHostProofIndex(context.Model);

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Same(model, context.Model);
        Assert.Equal(Facts(expected), Facts(actual));
        Assert.Equal(expected.IsEmpty, actual.IsEmpty);
        Assert.All(actual.Entities, entity => Assert.Same(model, entity.Metadata.Model));
        Assert.Contains(
            sources.Values,
            code => code.Contains(
                GraphCompiledModelBindings.AccessTypesAnnotationName,
                StringComparison.Ordinal));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public async Task WhenAll_ConcurrentGeneratedIndexAndTypedRequests_JoinCompleteSingleDescriptorInstances()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model => Configure(model, "host"));
        using var compiler = new GraphCompilerDriver();
        var result = await compiler.CompileAsync(
            Generate(ordinary, "GraphAcceptance.ConcurrentProofIndex"),
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var context = fixture.Create(model: ReadModel(result.Load()));
        var model = context.Model;

        // Act
        var results = await Task.WhenAll(
            Enumerable
                .Range(0, 32)
                .Select(index => Task.Run(() =>
                {
                    if ((index & 1) == 0)
                    {
                        _ = GraphModelMapping.Get(model, typeof(SelectedGraph));
                    }

                    return GraphModelMapping.GetHostProofIndex(model);
                })));

        var descriptor = GraphModelMapping.Get(model, typeof(SelectedGraph));

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.All(
            results,
            index =>
            {
                Assert.Same(results[0], index);
                Assert.Same(descriptor, Assert.Single(index.Definitions));
                Assert.NotEmpty(index.Entities);
                Assert.All(index.Entities, entity => Assert.NotEmpty(entity.Properties));
            });

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("missing-inventory")]
    [InlineData("wrong-inventory-type")]
    [InlineData("inventory-count")]
    [InlineData("duplicate-inventory")]
    [InlineData("foreign-inventory")]
    [InlineData("invalid-access")]
    [InlineData("null-access")]
    [InlineData("wrong-entry-type")]
    [InlineData("extra-inventory")]
    [InlineData("missing-entry")]
    [InlineData("ordinal-alias")]
    [InlineData("orphan-entry")]
    [InlineData("unknown-version")]
    [InlineData("duplicate-token")]
    [InlineData("record-arity")]
    [InlineData("invalid-json")]
    [InlineData("null-manifest-and-missing-inventory")]
    [InlineData("integer-manifest-and-missing-inventory")]
    public async Task GetHostProofIndex_ActualGeneratedIndex_RejectsMalformedInventoryOrManifestWithoutTypeFallback(
        string fault
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model => Configure(model, "host"));
        using var compiler = new GraphCompilerDriver();
        await using var services = GraphModelParityTests.DesignServices(ordinary);
        var sources = Generate(ordinary, "GraphAcceptance.InvalidProofIndex");
        var changed = Corrupt(
            sources,
            ordinary.GetService<IDesignTimeModel>()
                .Model,
            services,
            fault);

        var result = await compiler.CompileAsync(
            changed,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var context = fixture.Create(model: ReadModel(result.Load()));

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => GraphModelMapping.GetHostProofIndex(context.Model));

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal(
            GraphMappingFailureReason.InvalidManifest,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);

        Assert.NotEqual(
            sources.Values

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray(),
            changed.Values

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray());

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static Dictionary<string, string> Generate(
        MappingContext context,
        string modelNamespace
    )
    {
        using var services = GraphModelParityTests.DesignServices(context);
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(MappingContext),
            ModelNamespace = modelNamespace,
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        return services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(
                context.GetService<IDesignTimeModel>()
                    .Model,
                options)
            .ToDictionary(file => file.Path, file => file.Code);
    }

    private static IModel ReadModel(
        Assembly assembly
    )
    {
        var type = assembly
            .GetTypes()
            .Single(candidate => typeof(IModel).IsAssignableFrom(candidate)
                && candidate.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

        return (IModel)type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
    }

    private static string[] Facts(
        GraphHostProofModelIndex index
    ) => index
        .Entities
        .SelectMany(entity =>
            entity.Properties.Select(property => entity.Metadata.Name
                + ":"
                + property.Metadata.DeclaringType.Name
                + ":"
                + property.Metadata.Name
                + ":"
                + property.OutputRoles
                + ":"
                + property.SnapshotComparer.Type))
        .Prepend(string.Join(",", index.Definitions.Select(definition => definition.AccessType.FullName)))
        .Order(StringComparer.Ordinal)

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static Dictionary<string, string> Corrupt(
        Dictionary<string, string> sources,
        IModel model,
        IServiceProvider services,
        string fault
    )
    {
        const string inventoryPrefix = "AddAnnotation(\"Doka:Graph:KnownAccessTypes\",";
        const string entryPrefix = "AddAnnotation(\"Doka:Graph:KnownAccessTypes:1\",";
        const string? selected = "typeof(global::Doka.EntityFrameworkCore.Graph.Tests."
            + "GraphHostProofModelIndexTests.SelectedGraph)";

        const string? foreign = "typeof(global::Doka.EntityFrameworkCore.Graph.Tests."
            + "GraphHostProofModelIndexTests.ForeignGraph)";

        var replacement = fault switch
        {
            "duplicate-inventory" => selected,
            "foreign-inventory" => foreign,
            "invalid-access" => "typeof(string)",
            "null-access" => "null",
            "wrong-entry-type" => "\"wrong\"",
            _ => null,
        };

        if (replacement is not null)
        {
            return sources.ToDictionary(
                pair => pair.Key,
                pair => pair.Value.Replace(
                    entryPrefix,
                    entryPrefix + replacement + ");\n            AddAnnotation(\"Doka:Graph:IgnoredInventory:1\",",
                    StringComparison.Ordinal));
        }

        if (fault is "wrong-inventory-type" or "inventory-count")
        {
            var value = fault is "wrong-inventory-type"
                ? "\"wrong\""
                : "0";

            return sources.ToDictionary(
                pair => pair.Key,
                pair => pair.Value.Replace(
                    inventoryPrefix,
                    inventoryPrefix + value + ");\n            AddAnnotation(\"Doka:Graph:IgnoredInventory\",",
                    StringComparison.Ordinal));
        }

        if (fault is "missing-inventory" or "missing-entry" or "ordinal-alias")
        {
            var from = fault is "missing-inventory"
                ? "\"Doka:Graph:KnownAccessTypes"
                : "\"Doka:Graph:KnownAccessTypes:1\"";

            var to = fault switch
            {
                "ordinal-alias" => "\"Doka:Graph:KnownAccessTypes:01\"",
                "missing-entry" => "\"Doka:Graph:IgnoredInventory:1\"",
                _ => "\"Doka:Graph:IgnoredInventory",
            };

            return sources.ToDictionary(
                pair => pair.Key,
                pair => pair.Value.Replace(from, to, StringComparison.Ordinal));
        }

        if (fault is "extra-inventory")
        {
            return sources.ToDictionary(
                pair => pair.Key,
                pair => pair.Value.Replace(
                    inventoryPrefix,
                    "AddAnnotation(\"Doka:Graph:KnownAccessTypes:2\", "
                    + foreign
                    + ");\n            "
                    + inventoryPrefix,
                    StringComparison.Ordinal));
        }

        if (fault is "orphan-entry")
        {
            return sources.ToDictionary(
                pair => pair.Key,
                pair => pair
                    .Value
                    .Replace(
                        inventoryPrefix,
                        "AddAnnotation(\"Doka:Graph:IgnoredInventory\",",
                        StringComparison.Ordinal)
                    .Replace("\"Doka:Graph:Manifest\"", "\"Doka:Graph:IgnoredManifest\"", StringComparison.Ordinal));
        }

        var manifest = (string)model.FindAnnotation(GraphManifest.AnnotationName)!.Value!;
        var helper = services.GetRequiredService<ICSharpHelper>();
        var original = helper.Literal(manifest);

        if (fault is "null-manifest-and-missing-inventory" or "integer-manifest-and-missing-inventory")
        {
            var wrongValue = fault is "null-manifest-and-missing-inventory"
                ? "null"
                : "42";

            return sources.ToDictionary(
                pair => pair.Key,
                pair => pair
                    .Value
                    .Replace("\"Doka:Graph:KnownAccessTypes", "\"Doka:Graph:IgnoredInventory", StringComparison.Ordinal)
                    .Replace(original, wrongValue, StringComparison.Ordinal));
        }

        var root = JsonNode.Parse(manifest)!;

        switch (fault)
        {
            case "unknown-version": root[0] = 999; break;
            case "duplicate-token": root[1]![0]![0] = root[1]![1]![0]!.GetValue<string>(); break;
            case "record-arity":
                root[1]![0]!
                    .AsArray()
                    .RemoveAt(1); break;
        }

        var altered = helper.Literal(
            fault is "invalid-json"
                ? "["
                : root.ToJsonString());

        return sources.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.Replace(original, altered, StringComparison.Ordinal));
    }

    private static void Configure(
        ModelBuilder model,
        string mode,
        bool hostNodes = false,
        bool shared = false,
        int payloadLength = 16
    )
    {
        model
            .Entity<ProofScope>()
            .ToTable("ProofScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<ProofScope>()
            .Property(row => row.PublicId)
            .ValueGeneratedNever();

        model
            .Entity<ProofNode>()
            .ToTable("ProofNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<ProofNode>()
            .Property(row => row.PublicId)
            .ValueGeneratedNever();

        model
            .Entity<ProofNode>()
            .Property(row => row.Lifetime)
            .ValueGeneratedNever();

        model
            .Entity<ProofNode>()
            .Property(row => row.UnrelatedComputed)
            .HasMaxLength(payloadLength)
            .ValueGeneratedOnAddOrUpdate();

        model
            .Entity<ProofNode>()
            .Property(row => row.Version)
            .HasColumnName("ProofVersion")
            .ValueGeneratedOnAddOrUpdate()
            .Metadata
            .SetValueComparer(Bytes());

        model
            .Entity<ProofEdge>()
            .ToTable("ProofEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<ProofEdge>()
            .Property(row => row.LogicalId)
            .ValueGeneratedOnAdd();

        model
            .Entity<ProofEdge>()
            .HasOne(row => row.Source)
            .WithMany()
            .HasForeignKey(row => row.FromStorageId)
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<ProofEdge>()
            .HasOne(row => row.Target)
            .WithMany()
            .HasForeignKey(row => row.ToStorageId)
            .OnDelete(DeleteBehavior.Restrict);

        if (shared)
        {
            model
                .Entity<ProofDetails>()
                .ToTable("ProofNodes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            model
                .Entity<ProofDetails>()
                .Property(row => row.SharedVersion)
                .HasColumnName("ProofVersion")
                .ValueGeneratedOnAddOrUpdate()
                .Metadata
                .SetValueComparer(Bytes());

            model
                .Entity<ProofNode>()
                .HasOne(row => row.Details)
                .WithOne()
                .HasForeignKey<ProofDetails>(row => row.StorageId);
        }
        else
        {
            model
                .Entity<ProofNode>()
                .Ignore(row => row.Details);
        }

        Declare<SelectedGraph>(model, mode, hostNodes);
        Declare<UnselectedGraph>(model, "none", hostNodes);
    }

    private static void Declare<TGraph>(
        ModelBuilder model,
        string mode,
        bool hostNodes
    )
        where TGraph : GraphAccess
    {
        model.HasGraph<TGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<ProofScope>(instance => instance.HasGraphKey(row => row.PublicId));

            void Node(
                NodeBuilder<ProofNode> node
            )
            {
                node
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.PublicId);

                if (mode is "host")
                {
                    node
                        .HasVersion(row => row.Version)
                        .HasIncarnation(row => row.Lifetime);
                }

                if (mode is "private")
                {
                    node.PrivateProofs(proof => proof
                        .Version()
                        .Incarnation()
                        .ToTable("SelectedNodeProofs"));
                }
            }

            if (hostNodes)
            {
                graph.HostNodes<ProofNode>(Node);
            }
            else
            {
                graph.Nodes<ProofNode>(Node);
            }

            graph.Edges<ProofEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.LogicalId)
                .HasSourceReference(row => row.Source)
                .HasTargetReference(row => row.Target));

            if (mode is "private")
            {
                graph.PrivateInstanceProofs(proof => proof
                    .Version()
                    .ToTable("SelectedInstanceProofs"));
            }
        });
    }

    // WHY: EF can emit Enumerable calls as extension syntax which C# 14 rebinds to Span methods.
    // Exact known Host methods and Array.Clone preserve the selected semantics in real generated code.
    private static ValueComparer<byte[]> Bytes() => new(
        (left, right) => SelectedGraph.BytesEqual(left, right),
        value => SelectedGraph.BytesHash(value),
        value => (byte[])value.Clone());

    private static void ConfigureSplitInstances(
        ModelBuilder model,
        bool reverse,
        bool globalProof,
        string variant = "branches"
    )
    {
        model
            .Entity<SplitScopeA>()
            .ToTable("SplitScopesA")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<SplitScopeA>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<SplitScopeB>()
            .ToTable("SplitScopesB")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<SplitScopeB>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<SplitNode>()
            .ToTable("SplitNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<SplitNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        if (variant is "duplicate")
        {
            model
                .Entity<SplitDuplicate>()
                .ToTable("SplitDuplicate")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);
        }

        if (variant is "allmapped")
        {
            model
                .Entity<SplitMapped>()
                .ToTable("SplitMapped")
                .UseStorageEngine("InnoDB")
                .HasKey(row => new
                {
                    row.Kind,
                    row.Id,
                });
        }

        var key = GraphKey.Components(
            (SplitScopeKey value) => new
            {
                value.Kind,
                value.Id,
            },
            parts => new SplitScopeKey(parts.Kind, parts.Id));

        model.HasGraph<SplitGraph>(graph =>
        {
            graph.IsDirected();

            void A() => graph.Instances<SplitScopeA>(source => source
                .HasGraphKey(
                    key,
                    row => new
                    {
                        Kind = (byte)0,
                        row.Id,
                    })
                .PrivateProofs(proof => proof
                    .Version()
                    .ToTable("SplitSourceAProofs")));

            void B() => graph.Instances<SplitScopeB>(source => source
                .HasGraphKey(
                    key,
                    row => new
                    {
                        Kind = (byte)1,
                        row.Id,
                    }));

            if (reverse)
            {
                B();
                A();
            }
            else
            {
                A();
                B();
            }

            graph.Nodes<SplitNode>(source => source
                .HasGraphKey(
                    key,
                    row => new
                    {
                        row.Kind,
                        Id = row.GraphId,
                    })
                .HasNodeKey(row => row.Id));

            if (variant is "duplicate")
            {
                graph.Instances<SplitDuplicate>(source => source
                    .HasGraphKey(
                        key,
                        row => new
                        {
                            Kind = (byte)0,
                            row.Id,
                        }));
            }

            if (variant is "allmapped")
            {
                graph.Instances<SplitMapped>(source => source.HasGraphKey(
                    key,
                    row => new
                    {
                        row.Kind,
                        row.Id,
                    }));
            }

            if (globalProof)
            {
                graph.PrivateInstanceProofs(proof => proof
                    .Version()
                    .ToTable("SplitInstanceProofs"));
            }
        });
    }

    private static void ConfigureFamilyVariant(
        ModelBuilder model,
        string variant,
        bool reverse
    )
    {
        if (variant is "correlated" or "mixed")
        {
            ConfigureCorrelatedInstances(model, reverse, variant is "mixed");
        }
        else
        {
            ConfigureSplitInstances(model, reverse, true, variant);
        }
    }

    private static void ConfigureCorrelatedInstances(
        ModelBuilder model,
        bool reverse,
        bool mixed
    )
    {
        model
            .Entity<CorrelatedA>()
            .ToTable("CorrelatedA")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Flavor,
                row.Id,
            });

        model
            .Entity<CorrelatedB>()
            .ToTable("CorrelatedB")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Kind,
                row.Id,
            });

        model
            .Entity<CorrelatedNode>()
            .ToTable("CorrelatedNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        var key = GraphKey.Components(
            (CorrelatedKey value) => new
            {
                value.Kind,
                value.Flavor,
                value.Id,
            },
            parts => new CorrelatedKey(parts.Kind, parts.Flavor, parts.Id));

        model.HasGraph<CorrelatedGraph>(graph =>
        {
            graph.IsDirected();

            void A() => graph.Instances<CorrelatedA>(source =>
            {
                if (mixed)
                {
                    source.HasGraphKey(
                        key,
                        row => new
                        {
                            Kind = (byte)0,
                            row.Flavor,
                            row.Id,
                        });
                }
                else
                {
                    source.HasGraphKey(
                        key,
                        row => new
                        {
                            Kind = (byte)0,
                            Flavor = (byte)1,
                            row.Id,
                        });
                }
            });

            void B() => graph.Instances<CorrelatedB>(source =>
            {
                if (mixed)
                {
                    source.HasGraphKey(
                        key,
                        row => new
                        {
                            row.Kind,
                            Flavor = (byte)0,
                            row.Id,
                        });
                }
                else
                {
                    source.HasGraphKey(
                        key,
                        row => new
                        {
                            Kind = (byte)1,
                            Flavor = (byte)0,
                            row.Id,
                        });
                }
            });

            if (reverse)
            {
                B();
                A();
            }
            else
            {
                A();
                B();
            }

            graph.Nodes<CorrelatedNode>(source => source
                .HasGraphKey(
                    key,
                    row => new
                    {
                        row.Kind,
                        row.Flavor,
                        Id = row.GraphId,
                    })
                .HasNodeKey(row => row.Id));

            graph.PrivateInstanceProofs(proof => proof
                .Version()
                .ToTable("SplitInstanceProofs"));
        });
    }

    private static void ConfigureRepresentation<T>(
        ModelBuilder model,
        string firstType,
        string secondType,
        string nodeType,
        bool reverse,
        bool globalProof = true
    )
        where T : notnull
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<RangeA<T>>()
            .ToTable("RangeA")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<RangeA<T>>()
            .Property(row => row.Id)
            .HasColumnType(firstType)
            .ValueGeneratedNever();

        model
            .Entity<RangeB<T>>()
            .ToTable("RangeB")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<RangeB<T>>()
            .Property(row => row.Id)
            .HasColumnType(secondType)
            .ValueGeneratedNever();

        model
            .Entity<RangeNode<T>>()
            .ToTable("RangeNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<RangeNode<T>>()
            .Property(row => row.GraphId)
            .HasColumnType(nodeType)
            .IsRequired();

        var key = GraphKey.Components(
            (RangeKey<T> value) => new
            {
                value.Kind,
                value.Id,
            },
            parts => new RangeKey<T>(parts.Kind, parts.Id));

        model.HasGraph<RangeGraph<T>>(graph =>
        {
            graph.IsDirected();

            void A() => graph.Instances<RangeA<T>>(source => source
                .HasGraphKey(
                    key,
                    row => new
                    {
                        Kind = (byte)0,
                        row.Id,
                    }));

            void B() => graph.Instances<RangeB<T>>(source => source
                .HasGraphKey(
                    key,
                    row => new
                    {
                        Kind = (byte)1,
                        row.Id,
                    }));

            if (reverse)
            {
                B();
                A();
            }
            else
            {
                A();
                B();
            }

            graph.Nodes<RangeNode<T>>(source => source
                .HasGraphKey(
                    key,
                    row => new
                    {
                        row.Kind,
                        Id = row.GraphId,
                    })
                .HasNodeKey(row => row.Id));

            if (globalProof)
            {
                graph.PrivateInstanceProofs(proof => proof
                    .Version()
                    .ToTable("RepresentationProofs"));
            }
        });
    }

    private sealed record ProofBoundaryFact(
        string Name,
        string[] Properties,
        Type[] Types,
        int? Length,
        string? StoreType
    );

    private sealed record OperationalFact(
        Type Logical,
        Type? PropertyProvider,
        Type? PropertyConverter,
        Type? NativeProvider,
        string StoreType
    );

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SplitDuplicate
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SplitMapped
    {
        public byte Kind { get; set; }
        public long Id { get; set; }
    }

    public readonly record struct CorrelatedKey(
        byte Kind,
        byte Flavor,
        long Id
    );

    public sealed class CorrelatedGraph : GraphAccess<CorrelatedKey, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CorrelatedA
    {
        public byte Flavor { get; set; }
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CorrelatedB
    {
        public byte Kind { get; set; }
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CorrelatedNode
    {
        public long Id { get; set; }
        public byte Kind { get; set; }
        public byte Flavor { get; set; }
        public long GraphId { get; set; }
    }

    public readonly record struct RangeKey<T>(
        byte Kind,
        T Id
    )
        where T : notnull;

    public sealed class RangeGraph<T> : GraphAccess<RangeKey<T>, long>
        where T : notnull;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RangeA<T>
        where T : notnull
    {
        public T Id { get; set; } = default!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RangeB<T>
        where T : notnull
    {
        public T Id { get; set; } = default!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RangeNode<T>
        where T : notnull
    {
        public long Id { get; set; }
        public byte Kind { get; set; }
        public T GraphId { get; set; } = default!;
    }

    public readonly record struct SplitScopeKey(
        byte Kind,
        long Id
    );

    public sealed class SplitGraph : GraphAccess<SplitScopeKey, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SplitScopeA
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SplitScopeB
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SplitNode
    {
        public long Id { get; set; }
        public byte Kind { get; set; }
        public long GraphId { get; set; }
    }

    public sealed class SelectedGraph : GraphAccess<Guid, Guid, Guid>
    {
        /// <summary>Compares complete bytes through an exact method also available to generated models.</summary>
        public static bool BytesEqual(
            byte[]? left,
            byte[]? right
        ) => StructuralComparisons.StructuralEqualityComparer.Equals(
            left,
            right);

        /// <summary>Hashes the complete bytes with the same structural equality contract.</summary>
        public static int BytesHash(
            byte[] value
        ) => StructuralComparisons.StructuralEqualityComparer.GetHashCode(value);
    }

    public sealed class UnselectedGraph : GraphAccess<Guid, Guid, Guid>;

    public sealed class ForeignGraph : GraphAccess<Guid, Guid, Guid>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ProofScope
    {
        public long StorageId { get; set; }
        public Guid PublicId { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ProofNode
    {
        public long StorageId { get; set; }
        public Guid GraphId { get; set; }
        public Guid PublicId { get; set; }
        public Guid Lifetime { get; set; }
        public byte[] Version { get; set; } = [];
        public string UnrelatedComputed { get; set; } = "";
        public ProofDetails? Details { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ProofDetails
    {
        public long StorageId { get; set; }
        public byte[] SharedVersion { get; set; } = [];
        public string Unrelated { get; set; } = "";
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ProofEdge
    {
        public long StorageId { get; set; }
        public Guid GraphId { get; set; }
        public Guid LogicalId { get; set; }
        public long FromStorageId { get; set; }
        public long ToStorageId { get; set; }
        public ProofNode Source { get; set; } = null!;
        public ProofNode Target { get; set; } = null!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class UnrelatedEntity
    {
        public long Id { get; set; }
    }
}
