namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphInvalidModelTests
{
    [Theory]
    [InlineData("endpoint")]
    [InlineData("default")]
    public void GraphInvalidModel_Late_ChangesToSelectedEndpointOrDeclaredCreationDefaultAreRejected(
        string changed
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        var ranAfterCapture = false;
        var ownerField = typeof(GraphIndexOwnership).GetField(
            "s_models",
            BindingFlags.NonPublic | BindingFlags.Static)!;

        var owners = (ConditionalWeakTable<
            IConventionModel, GraphIndexOwnership.Ownership>)ownerField.GetValue(null)!;

        var checks = typeof(GraphConstraintReconciler)
            .GetField(
                "s_kindChecks",
                BindingFlags.NonPublic | BindingFlags.Static)!
            .GetValue(null)!;

        var tryGetChecks = checks
            .GetType()
            .GetMethod("TryGetValue")!;

        IConventionModel? source = null;
        var hadIndexOwnership = false;
        var hadKindCheckOwnership = false;
        using var context = fixture.Create(
            model =>
            {
                MappingDefinitions.ConfigureBasic(model);
                model
                    .Entity<BasicEdge>()
                    .Property(row => row.Note)
                    .HasDefaultValue("before");

                model.HasGraph<BasicGraph>(graph => graph.Edges<BasicEdge>(edge => edge
                    .HasData(
                        new GraphData<string?>("declared-default"),
                        data => data
                            .SetConstant(row => row.Note, "supplied"))));
            },
            conventions: conventions => conventions.Conventions.Add(provider => new MappingFinalizingProbe(model =>
            {
                source = model;
                ranAfterCapture = model.FindAnnotation("Doka:Graph:Manifest") is not null;
                hadIndexOwnership = owners.TryGetValue(model, out _);
                hadKindCheckOwnership = (bool)tryGetChecks.Invoke(checks, [model, null])!;
                var edge = ((IMutableModel)model).FindEntityType(typeof(BasicEdge))!;
                if (changed == "endpoint")
                {
                    edge
                        .FindProperty("FromId")!
                        .SetColumnName("changed_from");
                }
                else
                {
                    edge
                        .FindProperty("Note")!
                        .SetDefaultValue("after");
                }
            })));

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => context.Model);

        // Assert
        Assert.True(ranAfterCapture);
        Assert.Equal(
            GraphMappingFailureReason.ModelChangedAfterQualification,
            Assert.IsType<GraphMappingException>(error)
                .Reason);

        Assert.NotNull(source);
        Assert.True(
            Assert.IsType<AnnotatableBase>(source, exactMatch: false)
                .IsReadOnly);

        Assert.True(hadIndexOwnership);
        Assert.True(hadKindCheckOwnership);
        var retainsIndexes = owners.TryGetValue(source, out _);
        var retainsChecks = (bool)tryGetChecks.Invoke(checks, [source, null])!;
        Assert.False(
            retainsIndexes || retainsChecks,
            "Rejected read-only model retained temporary ownership: indexes="
            + retainsIndexes
            + "; kind checks="
            + retainsChecks);

        GC.KeepAlive(source);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("value")]
    [InlineData("key")]
    [InlineData("provider")]
    public void GraphInvalidModel_SelectedComparerContext_CaptureIsRejectedBeforeGettersOrSnapshotCallbacks(
        string selected
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var captured = fixture.Create(MappingDefinitions.ConfigureBasic);
        var probe = new MappingCaptureProbe(captured);
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            if (selected == "value")
            {
                var comparer = new ValueComparer<string?>(
                    (left, right) => left == right && probe.Context.TenantId == 0,
                    value => value == null
                        ? 0
                        : value.GetHashCode(),
                    value => probe.Snapshot(value));

                model
                    .Entity<BasicEdge>()
                    .Property(row => row.Note)
                    .Metadata
                    .SetValueComparer(comparer);

                model.HasGraph<BasicGraph>(graph => graph.Edges<BasicEdge>(edge => edge
                    .HasData(
                        new GraphData<string?>("captured-comparer"),
                        data => data
                            .SetConstant(row => row.Note, "seed"))));
            }
            else
            {
                var comparer = new ValueComparer<long>(
                    (left, right) => left == right && probe.Context.TenantId == 0,
                    value => value.GetHashCode(),
                    value => probe.SnapshotKey(value));

                var property = model
                    .Entity<BasicNode>()
                    .Property(row => row.Id)
                    .Metadata;

                if (selected == "provider")
                {
                    property.SetProviderValueComparer(comparer);
                }
                else
                {
                    property.SetValueComparer(comparer);
                }
            }
        });

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => context.Model);

        // Assert
        Assert.Equal(
            GraphMappingFailureReason.ContextCapture,
            Assert.IsType<GraphMappingException>(error)
                .Reason);

        Assert.Equal(0, probe.GetterCalls);
        Assert.Equal(0, probe.SnapshotCalls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GraphInvalidModel_GeneratedFixedProofKeyConverter_UsesTheSameContextCaptureGuard()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var captured = fixture.Create(MappingDefinitions.ConfigureBasic);
        var probe = new MappingCaptureProbe(captured);
        CapturingConverterProbe.Current.Value = probe;
        try
        {
            using var context = fixture.Create(
                MappingDefinitions.ConfigureFixed,
                conventions: conventions => conventions
                    .Properties<FamilyId>()
                    .HaveConversion<CapturingFamilyIdConverter>());

            // Act
            // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            var error = Record.Exception(() => context.Model);

            // Assert
            Assert.Equal(
                GraphMappingFailureReason.ContextCapture,
                Assert.IsType<GraphMappingException>(error)
                    .Reason);

            Assert.Equal(0, probe.GetterCalls);
            Assert.Equal(0, probe.SnapshotCalls);
            Assert.Equal(0, fixture.Guard.OpenAttempts);
        }
        finally
        {
            CapturingConverterProbe.Current.Value = null;
        }
    }

    [Theory]
    [InlineData(GraphKind.Directed)]
    [InlineData(GraphKind.Undirected)]
    public void GraphInvalidModel_NestedNodeKind_CannotReplaceTheMissingRootSimpleEdgeKindInAnOwnerLayout(
        GraphKind kind
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => MappingDefinitions.ConfigureMalformedSimpleOwner(model, kind));

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the owning using scope ends.
        // ReSharper disable once AccessToDisposedClosure
        var capturedError = Record.Exception(() => context.Model);

        // Assert
        var error = Assert.IsType<GraphMappingException>(capturedError);

        Assert.Equal(GraphMappingFailureReason.InvalidModel, error.Reason);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GraphInvalidModel_ExplicitlyNullableNativeNodeIdentity_IsRejectedEvenWithANonnullableClrDeclaration()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            model
                .Entity<TextNode>()
                .ToTable("NullableTextNodes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            model
                .Entity<TextNode>()
                .Property(row => row.Id)
                .IsRequired(false)
                .HasMaxLength(64);

            model.HasGraph<TextGraph>(graph =>
            {
                graph
                    .IsDirected()
                    .FixedInstance(Guid.Empty);

                graph.Nodes<TextNode>(node => node.HasNodeKey(row => row.Id));
            });
        });

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the owning using scope ends.
        // ReSharper disable once AccessToDisposedClosure
        var capturedError = Record.Exception(() => context.Model);

        // Assert
        var error = Assert.IsType<GraphMappingException>(capturedError);

        Assert.Equal(GraphMappingFailureReason.CanonicalKeyTypeMismatch, error.Reason);
        Assert.Contains("nullable native component", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GraphInvalidModel_SelectedValueConverter_CannotCaptureAContextInASharedGraphBinding()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var captured = fixture.Create(MappingDefinitions.ConfigureBasic);

        // WHY: This negative model deliberately captures the live context so validation must reject the mapping.
        // ReSharper disable once AccessToDisposedClosure
        var converter = new ValueConverter<long, long>(value => value + captured.TenantId, value => value);
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model
                .Entity<BasicNode>()
                .Property(row => row.Id)
                .HasConversion(converter);
        });

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the owning using scope ends.
        // ReSharper disable once AccessToDisposedClosure
        var capturedError = Record.Exception(() => context.Model);

        // Assert
        var error = Assert.IsType<GraphMappingException>(capturedError);

        Assert.Equal(GraphMappingFailureReason.ContextCapture, error.Reason);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GraphInvalidModel_EfPropertyComponentGenericType_MustMatchTheExistingShadowProperty()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => MappingDefinitions.ConfigureShadowComponents(
            model,
            wrongMappedType: true));

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the owning using scope ends.
        // ReSharper disable once AccessToDisposedClosure
        var capturedError = Record.Exception(() => context.Model);

        // Assert
        var error = Assert.IsType<GraphMappingException>(capturedError);

        Assert.Equal(GraphMappingFailureReason.CanonicalKeyTypeMismatch, error.Reason);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Rejects each unsupported component grammar before publishing model entities.</summary>
    [Theory]
    [InlineData("call")]
    [InlineData("dynamic-name")]
    [InlineData("wrong-target")]
    [InlineData("canonical-split")]
    [InlineData("canonical-compose")]
    public void
        GraphInvalidModel_CompositeParts_RejectArbitraryCallsDynamicNamesWrongTargetsAndCanonicalEfPropertyCalls(
            string variant
        )
    {
        // Arrange
        var key = GraphKey.Components(
            (ResourceKey value) => new
            {
                value.Kind,
                value.LocalId,
            },
            parts => new ResourceKey(parts.Kind, parts.LocalId));

        var model = new ModelBuilder();
        Action declare = variant switch
        {
            "call" => () => model.HasGraph<ScimGraph>(graph => graph.Nodes<ResourceRow>(node => node.HasNodeKey(
                key,
                row => new
                {
                    Kind = ReadKind(row),
                    row.LocalId,
                }))),
            "dynamic-name" => () => model.HasGraph<ScimGraph>(graph => graph.Nodes<ResourceRow>(node => node.HasNodeKey(
                key,
                row => new
                {
                    Kind = EF.Property<byte>(row, row.SourceId.ToString()),
                    row.LocalId,
                }))),
            "wrong-target" => () => model.HasGraph<ScimGraph>(graph => graph.Nodes<ResourceRow>(node => node.HasNodeKey(
                key,
                row => new
                {
                    Kind = EF.Property<byte>(new ResourceRow(), "Kind"),
                    row.LocalId,
                }))),
            "canonical-split" => () => GraphKey.Components(
                (ResourceKey value) => new
                {
                    Kind = EF.Property<byte>(value, "Kind"),
                    value.LocalId,
                },
                parts => new ResourceKey(parts.Kind, parts.LocalId)),
            "canonical-compose" => () => GraphKey.Components(
                (ResourceKey value) => new
                {
                    value.Kind,
                    value.LocalId,
                },
                parts => new ResourceKey(EF.Property<byte>(parts, "Kind"), parts.LocalId)),
            _ => throw new ArgumentOutOfRangeException(nameof(variant)),
        };

        // Act
        var failure = Record.Exception(declare);

        // Assert
        Assert.IsType<ArgumentException>(failure);
        Assert.Empty(model.Model.GetEntityTypes());
    }
}
