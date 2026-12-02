namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphInvalidModelTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GraphInvalidModel_EndpointNavigation_RejectsNativeFKsThatMapADifferentGraphScope(
        bool targetEndpoint
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureScim(model);
            model
                .Entity<MembershipRow>()
                .Property<Guid>("OtherTenant");

            model
                .Entity<MembershipRow>()
                .Property<Guid>("OtherSource");

            if (targetEndpoint)
            {
                model
                    .Entity<MembershipRow>()
                    .HasOne(row => row.Group)
                    .WithMany()
                    .HasForeignKey("OtherTenant", "OtherSource", "GroupKind", "GroupLocalId")
                    .OnDelete(DeleteBehavior.Restrict);
            }
            else
            {
                model
                    .Entity<MembershipRow>()
                    .HasOne(row => row.Member)
                    .WithMany()
                    .HasForeignKey("OtherTenant", "OtherSource", "MemberKind", "MemberLocalId")
                    .OnDelete(DeleteBehavior.Restrict);
            }
        });

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the owning using scope ends.
        // ReSharper disable once AccessToDisposedClosure
        var capturedError = Record.Exception(() => context.Model);

        // Assert
        var error = Assert.IsType<GraphMappingException>(capturedError);

        Assert.Equal(GraphMappingFailureReason.EndpointIdentityMismatch, error.Reason);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GraphInvalidModel_MistypedEfPropertyComponent_IsRejectedWithoutCreatingAShadowProperty()
    {
        // Arrange
        ModelBuilder? host = null;
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            host = model;
            MappingDefinitions.ConfigureShadowComponents(model, mistypedPart: true);
        });

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the owning using scope ends.
        // ReSharper disable once AccessToDisposedClosure
        var capturedError = Record.Exception(() => context.Model);

        // Assert
        var error = Assert.IsType<GraphMappingException>(capturedError);

        Assert.Equal(GraphMappingFailureReason.UnmappedProperty, error.Reason);
        Assert.Null(
            host!.Model
                .FindEntityType(typeof(ResourceRow))!
                .FindProperty("ShadowKnd"));

        Assert.NotNull(
            host.Model
                .FindEntityType(typeof(ResourceRow))!
                .FindProperty("ShadowKind"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GraphInvalidModel_OwnedRow_FilterReadsDoNotSupplyRequiredCreationFieldsButHostDefaultsDo(
        bool hostDefault
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureRoutes(model);

            if (!hostDefault)
            {
                model
                    .Entity<EdgeWindow>()
                    .Property(row => row.Enabled)
                    .Metadata
                    .RemoveAnnotation("Relational:DefaultValue");
            }

            model.HasGraph<RouteGraph>(graph => graph.Edges<RouteEdge>(edge => edge.Validity(validity => validity
                .MultipleIntervals()
                .Intervals<EdgeWindow>(window => window.WhereSource(row => row.Enabled)))));
        });

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(context.Graph<RouteGraph>);

        // Assert
        if (hostDefault)
        {
            Assert.Null(error);
            var source = OfflineModelFixture.Source<EdgeWindow>(
                GraphModelMapping.Get(
                    context.Model,
                    typeof(RouteGraph)));

            Assert.Contains(
                source.CreationProperties,
                property => property.Property.Name == "Enabled"
                    && property.ValueSource == GraphCreationValueSource.HostDefault);
        }
        else
        {
            Assert.Equal(
                GraphMappingFailureReason.RequiredValueMissing,
                Assert.IsType<GraphMappingException>(error)
                    .Reason);
        }
    }

    [Fact]
    public void GraphInvalidModel_GraphSourceExpressions_RejectCapturedContexts()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var captured = fixture.Create(MappingDefinitions.ConfigureBasic);
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph.Nodes<BasicNode>(node =>

                // WHY: This negative model deliberately captures the live context so validation must reject the
                // mapping.
                // ReSharper disable once AccessToDisposedClosure
                node.WhereSource(row => row.TenantId == captured.TenantId)));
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
    public void GraphInvalidModel_GraphSourceExpressions_RejectCapturedModelBuildersWithoutAContextCapture()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(static model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph.Nodes<BasicNode>(node => node
                .WhereSource(row => row.IsActive && model.Model.FindEntityType(typeof(BasicNode)) != null)));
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

    [Theory]
    [InlineData("missing-kind", GraphMappingFailureReason.InvalidModel)]
    [InlineData("protected-key", GraphMappingFailureReason.ProtectedWrite)]
    [InlineData("host-proof-table", GraphMappingFailureReason.SchemaConflict)]
    [InlineData("shared-proof-table", GraphMappingFailureReason.SchemaConflict)]
    public void GraphInvalidModel_InvalidStructuralWriteAndPrivateTableContracts_AreRejected(
        string variant,
        GraphMappingFailureReason expected
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasicHost(model);

            if (variant == "missing-kind")
            {
                model.HasGraph<BasicGraph>(graph =>
                {
                    graph.Instances<BasicScope>(instance => instance.HasGraphKey(row => row.Id));
                    graph.Nodes<BasicNode>(node => node
                        .HasGraphKey(row => row.GraphId)
                        .HasNodeKey(row => row.Id));
                });

                return;
            }

            MappingDefinitions.DeclareBasic(model);
            model.HasGraph<BasicGraph>(graph =>
            {
                if (variant == "protected-key")
                {
                    graph.Nodes<BasicNode>(node => node.HasData(
                        new GraphData<long>("overwrite-id"),
                        data => data.Value(row => row.Id)));
                }
                else
                {
                    var table = variant == "host-proof-table"
                        ? "BasicNodes"
                        : "SharedProofs";

                    graph.Nodes<BasicNode>(node => node.PrivateProofs(proof => proof
                        .Version()
                        .ToTable(table)));

                    if (variant == "shared-proof-table")
                    {
                        graph.Edges<BasicEdge>(edge => edge.PrivateProofs(proof => proof
                            .Version()
                            .ToTable(table)));
                    }
                }
            });
        });

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the owning using scope ends.
        // ReSharper disable once AccessToDisposedClosure
        var capturedError = Record.Exception(() => context.Model);

        // Assert
        var error = Assert.IsType<GraphMappingException>(capturedError);

        Assert.Equal(expected, error.Reason);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("canonical", "GX-MODEL-CANON")]
    [InlineData("private-conflict", "GX-PRIVATE-CONFLICT")]
    [InlineData("private-incomplete", "GX-PRIVATE-INCOMPLETE")]
    public void GraphInvalidModel_CompileValidDeclarations_FailDistinguishedMappingInvariantsBeforeIo(
        string variant,
        string expectedCode
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasicHost(model);

            if (variant == "canonical")
            {
                model.HasGraph<WrongKeyGraph>(graph =>
                {
                    graph.IsDirected();
                    graph.Instances<BasicScope>(instance => instance.HasGraphKey(row => row.Id));
                    graph.Nodes<BasicNode>(node => node
                        .HasGraphKey(row => row.GraphId)
                        .HasNodeKey(row => row.Id));
                });
            }
            else
            {
                MappingDefinitions.DeclareBasic(model);
                model.HasGraph<BasicGraph>(graph => graph.Nodes<BasicNode>(node =>
                {
                    if (variant == "private-conflict")
                    {
                        node
                            .HasVersion(row => row.Revision)
                            .PrivateProofs(proof => proof
                                .Version()
                                .ToTable("ConflictingProofs"));
                    }
                    else
                    {
                        node.PrivateProofs(proof => proof.Version());
                    }
                }));
            }
        });

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the owning using scope ends.
        // ReSharper disable once AccessToDisposedClosure
        var capturedError = Record.Exception(() => context.Model);

        // Assert
        var error = Assert.IsType<GraphMappingException>(capturedError);

        Assert.Equal(expectedCode, error.DiagnosticCode);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GraphInvalidModel_MistypedNamedRole_IsRejectedWithoutCreatingAProperty()
    {
        // Arrange
        ModelBuilder? host = null;
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            host = model;
            MappingDefinitions.ConfigureBasicHost(model);
            model.HasGraph<BasicGraph>(graph =>
            {
                graph.IsDirected();
                graph.Instances<BasicScope>(instance => instance.HasGraphKey(row => row.Id));
                graph.Nodes<BasicNode>(node => node
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey<long>("NdoeId"));
            });
        });

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the owning using scope ends.
        // ReSharper disable once AccessToDisposedClosure
        var capturedError = Record.Exception(() => context.Model);

        // Assert
        var error = Assert.IsType<GraphMappingException>(capturedError);

        Assert.Equal(GraphMappingFailureReason.UnmappedProperty, error.Reason);
        Assert.Null(
            host!.Model
                .FindEntityType(typeof(BasicNode))!
                .FindProperty("NdoeId"));
    }

    /// <summary>Reports the specific invalid component contract for each independently supplied shape.</summary>
    [Theory]
    [InlineData("repeat", "repeat")]
    [InlineData("missing", "duplicate")]
    [InlineData("ambiguous", "ambiguous")]
    public void GraphInvalidModel_ComponentShapes_RejectDuplicateMissingAndAmbiguousParts(
        string variant,
        string expected
    )
    {
        // Arrange
        Action create = variant switch
        {
            "repeat" => () => GraphKey.Components(
                (ScopeKey key) => new
                {
                    First = key.TenantId,
                    Second = key.TenantId,
                },
                parts => new ScopeKey(parts.First, parts.Second)),
            "missing" => () => GraphKey.Components(
                (ScopeKey key) => new
                {
                    key.TenantId,
                    key.SourceId,
                },
                parts => new ScopeKey(parts.TenantId, parts.TenantId)),
            "ambiguous" => () => GraphKey.Components(
                (ResourceKey key) => new AmbiguousParts(key.Kind, key.LocalId),
                parts => new ResourceKey(parts.Kind, parts.LocalId)),
            _ => throw new ArgumentOutOfRangeException(nameof(variant)),
        };

        // Act
        var captured = Record.Exception(create);

        // Assert
        var error = Assert.IsType<ArgumentException>(captured);
        Assert.Contains(expected, error.Message, StringComparison.OrdinalIgnoreCase);
    }
}
