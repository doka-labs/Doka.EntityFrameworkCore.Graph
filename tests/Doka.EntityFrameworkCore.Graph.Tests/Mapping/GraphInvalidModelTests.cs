namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class GraphInvalidModelTests
{
    [Fact]
    public void Descriptor_LateRenameOfAnUnselectedOptionalUnindexedCaption_RemainsValid()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        var ranAfterCapture = false;
        using var context = fixture.Create(
            model =>
            {
                MappingDefinitions.ConfigureBasic(model);
                model
                    .Entity<BasicNode>()
                    .Property<string?>("Caption")
                    .HasMaxLength(80)
                    .IsRequired(false);
            },
            conventions: conventions => conventions.Conventions.Add(_ => new MappingFinalizingProbe(model =>
            {
                ranAfterCapture = model.FindAnnotation("Doka:Graph:Manifest") is not null;
                ((IMutableModel)model)
                    .FindEntityType(typeof(BasicNode))!
                    .FindProperty("Caption")!
                    .SetColumnName("late_caption");
            })));

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);

        // Assert
        Assert.True(ranAfterCapture);
        Assert.Equal(
            "late_caption",
            OfflineModelFixture
                .Source<BasicNode>(descriptor)
                .Metadata
                .FindProperty("Caption")!
                .GetColumnName());

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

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

    /// <summary>Retains each authoritative role after an identical or rejected replacement declaration.</summary>
    [Theory]
    [InlineData("same")]
    [InlineData("node-key")]
    [InlineData("kind")]
    public void Descriptor_RepeatedIdenticalRoles_AreIdempotentAndConflictingRolesAreRejected(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        Exception? replacementFailure = null;
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            MappingDefinitions.DeclareBasic(model);
            if (variant is "node-key")
            {
                replacementFailure = Record.Exception(() => model.HasGraph<BasicGraph>(graph =>
                    graph.Nodes<BasicNode>(node => node.HasNodeKey(row => row.StorageId))));
            }
            else if (variant is "kind")
            {
                replacementFailure = Record.Exception(() => model.HasGraph<BasicGraph>(graph => graph.IsUndirected()));
            }
        });

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);

        // Assert
        if (variant is "same")
        {
            Assert.Null(replacementFailure);
        }
        else
        {
            Assert.IsType<InvalidOperationException>(replacementFailure);
        }

        Assert.Equal(3, descriptor.Sources.Count);
        Assert.Equal(
            "Id",
            OfflineModelFixture.Source<BasicNode>(descriptor)
                .Key!.Properties.Single()
                .Name);

        Assert.Equal(GraphKind.Directed, descriptor.Kind);
    }

    /// <summary>Preserves the same declaration owner after consecutive conflicting role replacements.</summary>
    [Fact]
    public void Descriptor_ConsecutiveConflictingRoles_LeaveTheOriginalDefinitionUnchanged()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        Exception? nodeKeyFailure = null;
        Exception? graphKindFailure = null;
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            MappingDefinitions.DeclareBasic(model);

            // WHY: Both failures must occur on this builder before finalization to verify consecutive recovery.
            nodeKeyFailure = Record.Exception(() => model.HasGraph<BasicGraph>(graph =>
                graph.Nodes<BasicNode>(node => node.HasNodeKey(row => row.StorageId))));

            graphKindFailure = Record.Exception(() => model.HasGraph<BasicGraph>(graph => graph.IsUndirected()));
        });

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);

        // Assert
        Assert.Equal(
            "The graph role 'NodeKey' is already configured differently.",
            Assert.IsType<InvalidOperationException>(nodeKeyFailure)
                .Message);

        Assert.Equal(
            "A graph definition cannot select conflicting structural kinds.",
            Assert.IsType<InvalidOperationException>(graphKindFailure)
                .Message);

        Assert.Equal(3, descriptor.Sources.Count);
        Assert.Equal(
            "Id",
            OfflineModelFixture.Source<BasicNode>(descriptor)
                .Key!.Properties.Single()
                .Name);

        Assert.Equal(GraphKind.Directed, descriptor.Kind);
    }

    [Fact]
    public void Descriptor_FailedCallback_KeepsPriorNestedDataAndCostDeclarations()
    {
        // Arrange
        var note = new GraphData<string?>("note");
        Exception? callbackFailure = null;
        var cost = GraphCosts.Int64("hop");
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph.Edges<BasicEdge>(edge => edge
                .HasData(note, data => data.Value(row => row.Note))
                .Costs(cost, value => value.Constant(1))));

            callbackFailure = Record.Exception(() => model.HasGraph<BasicGraph>(graph =>
            {
                graph.Edges<BasicEdge>(edge => edge
                    .HasData(note, data => data.SetConstant(row => row.Kind, EdgeKind.Directed))
                    .Costs(GraphCosts.Int64("new-cost"), value => value.Constant(5)));

                graph.Nodes<BasicNode>(node => node.WhereSource(row => row.IsActive));
                throw new CallbackFailure();
            }));
        });

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var edge = OfflineModelFixture.Source<BasicEdge>(descriptor);

        // Assert
        Assert.IsType<CallbackFailure>(callbackFailure);
        Assert.Equal(
            "Note",
            edge
                .Roles
                .Single(role => role.Kind == GraphRoleKind.DataAssignment)
                .Properties
                .Single()
                .Name);

        Assert.Equal(
            1L,
            edge.Roles.Single(role => role.Kind == GraphRoleKind.CostRead)
                .Constant!.Value);

        Assert.DoesNotContain(
            OfflineModelFixture.Source<BasicNode>(descriptor)
                .Roles,
            role => role.Kind == GraphRoleKind.SourceFilter);
    }

    [Fact]
    public void Descriptor_NamedPropertyConfiguredAfterDeclaration_IsResolvedAtFinalization()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasicHost(model);
            model.HasGraph<BasicGraph>(graph =>
            {
                graph.IsDirected();
                graph.Instances<BasicScope>(instance => instance.HasGraphKey(row => row.Id));
                graph.Nodes<BasicNode>(node => node
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey<long>("LateNodeId"));

                graph.Edges<BasicEdge>(edge => edge
                    .HasGraphKey(row => row.GraphId)
                    .HasSource(row => row.FromId)
                    .HasTarget(row => row.ToId));
            });

            model
                .Entity<BasicNode>()
                .Property<long>("LateNodeId");
        });

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);

        // Assert
        Assert.Equal(
            "LateNodeId",
            OfflineModelFixture
                .Source<BasicNode>(descriptor)
                .Key!
                .Properties
                .Single()
                .Name);

        Assert.True(
            context.Model
                .FindEntityType(typeof(BasicNode))!
                .FindProperty("LateNodeId")!
                .IsShadowProperty());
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

    /// <summary>Captures each supported component shape without invoking its composition constructor.</summary>
    [Theory]
    [InlineData("scalar")]
    [InlineData("anonymous")]
    [InlineData("record")]
    [InlineData("tuple")]
    [InlineData("throwing")]
    public void Create_ComponentShapes_SupportScalarAnonymousRecordAndTupleWithoutRunningConstructors(
        string shape
    )
    {
        // Arrange
        Func<object> create = shape switch
        {
            "scalar" => () => GraphKey.Components((PersonId key) => key.Value, value => new PersonId(value)),
            "anonymous" => () => GraphKey.Components(
                (ResourceKey key) => new
                {
                    key.Kind,
                    key.LocalId,
                },
                parts => new ResourceKey(parts.Kind, parts.LocalId)),
            "record" => () => GraphKey.Components(
                (ResourceKey key) => new ResourceParts(key.Kind, key.LocalId),
                parts => new ResourceKey(parts.Kind, parts.LocalId)),
            "tuple" => () => GraphKey.Components(

                // WHY: Key components are expression trees, which cannot contain tuple literals (CS8143).
                // ReSharper disable once SimplifyTupleCreation
                (ResourceKey key) => new ValueTuple<byte, long>(key.Kind, key.LocalId),
                parts => new ResourceKey(parts.Item1, parts.Item2)),
            "throwing" => () => GraphKey.Components(
                (ResourceKey key) => new ThrowingParts(key.Kind, key.LocalId),
                parts => new ResourceKey(parts.Kind, parts.LocalId)),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };

        // Act
        var result = create();

        // Assert
        Assert.NotNull(result);
    }

    /// <summary>Rejects case-folded member ambiguity before any component constructor can execute.</summary>
    [Fact]
    public void Components_CaseInsensitiveConstructorBinding_RequiresOneReadableMember()
    {
        // Arrange
        Expression<Func<PersonId, CaseFoldAmbiguousParts>> split = key => new CaseFoldAmbiguousParts(key.Value);
        Expression<Func<CaseFoldAmbiguousParts, PersonId>> compose = parts => new PersonId(parts.Id);

        // Act
        var failure = Record.Exception(() => GraphKey.Components(split, compose));

        // Assert
        var invalid = Assert.IsType<ArgumentException>(failure);
        Assert.Contains("ambiguous", invalid.Message, StringComparison.OrdinalIgnoreCase);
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

    /// <summary>Rejects each nonnegative contribution contract at its own declaration boundary.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GraphInvalidModel_NonnegativeConstants_RejectNegativeValues(
        bool duration
    )
    {
        // Arrange
        var model = new ModelBuilder();
        Action declare = duration
            ? () => model.HasGraph<BasicGraph>(graph => graph.Edges<BasicEdge>(edge => edge.Durations(
                new GraphDurations("negative"),
                value => value.Constant(TimeSpan.FromTicks(-1)))))
            : () => model.HasGraph<BasicGraph>(graph => graph.Edges<BasicEdge>(edge => edge.Costs(
                GraphCosts.Int64("negative"),
                value => value.Constant(-1))));

        // Act
        var failure = Record.Exception(declare);

        // Assert
        if (duration)
        {
            Assert.Equal(
                GraphDurationFailureReason.NegativeDuration,
                Assert.IsType<GraphDurationException>(failure)
                    .DurationReason);
        }
        else
        {
            Assert.Equal(
                GraphCostFailureReason.NegativeValue,
                Assert.IsType<GraphCostContractException>(failure)
                    .CostReason);
        }
    }

    /// <summary>Rejected declarations leave the same builder able to publish signed costs.</summary>
    [Fact]
    public void HasGraph_RejectedNonnegativeDeclarations_DoNotPoisonSignedCosts()
    {
        // Arrange
        var model = new ModelBuilder();

        // Act
        // WHY: Both rejected declarations precede success to exercise recovery of the same declaration owner.
        var costFailure = Record.Exception(() => model.HasGraph<BasicGraph>(graph =>
            graph.Edges<BasicEdge>(edge => edge.Costs(GraphCosts.Int64("negative"), cost => cost.Constant(-1)))));

        var durationFailure = Record.Exception(() => model.HasGraph<BasicGraph>(graph =>
            graph.Edges<BasicEdge>(edge => edge.Durations(
                new GraphDurations("negative"),
                duration => duration.Constant(TimeSpan.FromTicks(-1))))));

        var signed = model.HasGraph<BasicGraph>(graph => graph.Edges<BasicEdge>(edge => edge
            .Costs(GraphCosts.SignedInt64("signed-long"), cost => cost.Constant(-1))
            .Costs(GraphCosts.SignedDecimal("signed-decimal"), cost => cost.Constant(-0.5m))));

        // Assert
        Assert.Equal(
            GraphCostFailureReason.NegativeValue,
            Assert.IsType<GraphCostContractException>(costFailure)
                .CostReason);

        Assert.Equal(
            GraphDurationFailureReason.NegativeDuration,
            Assert.IsType<GraphDurationException>(durationFailure)
                .DurationReason);

        Assert.Same(model, signed);
    }

    private static byte ReadKind(
        ResourceRow row
    ) => row.Kind;

    private sealed class CallbackFailure : Exception;

    private sealed record ResourceParts(
        byte Kind,
        long LocalId
    );

    /// <summary>Supplies two type-compatible public members differing only in ordinal casing.</summary>
    private sealed class CaseFoldAmbiguousParts
    {
        // WHY: The key component expression binds this constructor shape; Graph must never run it, so it
        // throws instead of reading its values.
        // ReSharper disable UnusedParameter.Local
        public CaseFoldAmbiguousParts(
            Guid id
        )
        {
            throw new InvalidOperationException("The ambiguous component constructor must not execute.");
        }

        // ReSharper restore UnusedParameter.Local

        // WHY: This malformed declaration must be inspected without materializing the fixture.
        // ReSharper disable once UnassignedGetOnlyAutoProperty
        public Guid Id { get; }

        // WHY: Id and ID must coexist to exercise ordinal member ambiguity.
        // WHY: This malformed declaration must be inspected without materializing the fixture.
        // ReSharper disable once InconsistentNaming
        // ReSharper disable once UnassignedGetOnlyAutoProperty
        public Guid ID { get; }
    }

    private sealed class ThrowingParts
    {
        // WHY: The key component expression binds this constructor shape; Graph must never run it, so it
        // throws instead of reading its values.
        // ReSharper disable UnusedParameter.Local
        public ThrowingParts(
            byte kind,
            long localId
        )
        {
            throw new InvalidOperationException("Component constructor was executed during declaration.");
        }

        // ReSharper restore UnusedParameter.Local

        // WHY: This malformed declaration must be inspected without materializing the fixture.
        // ReSharper disable once UnassignedGetOnlyAutoProperty
        public byte Kind { get; }

        // WHY: This malformed declaration must be inspected without materializing the fixture.
        // ReSharper disable once UnassignedGetOnlyAutoProperty
        public long LocalId { get; }
    }

    private class BaseParts
    {
        // WHY: This malformed declaration must be inspected without materializing the fixture.
        // ReSharper disable once UnassignedGetOnlyAutoProperty
        public byte Kind { get; }
    }

    private sealed class AmbiguousParts : BaseParts
    {
        public new readonly byte Kind;

        public AmbiguousParts(
            byte kind,
            long localId
        )
        {
            Kind = kind;
            LocalId = localId;
        }

        public long LocalId { get; }
    }
}
