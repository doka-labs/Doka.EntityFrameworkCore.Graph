using System.Runtime.CompilerServices;

namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class GraphInvalidModelTests
{
    [Fact]
    public void LateRenameOfAnUnselectedOptionalUnindexedCaptionRemainsValid()
    {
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

        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);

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
    public void LateChangesToSelectedEndpointOrDeclaredCreationDefaultAreRejected(
        string changed
    )
    {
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

        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => context.Model);

        Assert.True(ranAfterCapture);
        Assert.Equal(
            GraphMappingFailureReason.ModelChangedAfterQualification,
            Assert.IsType<GraphMappingException>(error)
                .Reason);

        Assert.NotNull(source);
        Assert.True(
            Assert.IsAssignableFrom<AnnotatableBase>(source)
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
    public void SelectedComparerContextCaptureIsRejectedBeforeGettersOrSnapshotCallbacks(
        string selected
    )
    {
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

        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => context.Model);

        Assert.Equal(
            GraphMappingFailureReason.ContextCapture,
            Assert.IsType<GraphMappingException>(error)
                .Reason);

        Assert.Equal(0, probe.GetterCalls);
        Assert.Equal(0, probe.SnapshotCalls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GeneratedFixedProofKeyConverterUsesTheSameContextCaptureGuard()
    {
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

            // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            var error = Record.Exception(() => context.Model);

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
    public void NestedNodeKindCannotReplaceTheMissingRootSimpleEdgeKindInAnOwnerLayout(
        GraphKind kind
    )
    {
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => MappingDefinitions.ConfigureMalformedSimpleOwner(model, kind));

        var error = Assert.Throws<GraphMappingException>(() => context.Model);

        Assert.Equal(GraphMappingFailureReason.InvalidModel, error.Reason);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void ExplicitlyNullableNativeNodeIdentityIsRejectedEvenWithANonnullableCLRDeclaration()
    {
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

        var error = Assert.Throws<GraphMappingException>(() => context.Model);

        Assert.Equal(GraphMappingFailureReason.CanonicalKeyTypeMismatch, error.Reason);
        Assert.Contains("nullable native component", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void SelectedValueConverterCannotCaptureAContextInASharedGraphBinding()
    {
        using var fixture = new OfflineModelFixture();
        using var captured = fixture.Create(MappingDefinitions.ConfigureBasic);
        var converter = new ValueConverter<long, long>(value => value + captured.TenantId, value => value);
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model
                .Entity<BasicNode>()
                .Property(row => row.Id)
                .HasConversion(converter);
        });

        var error = Assert.Throws<GraphMappingException>(() => context.Model);

        Assert.Equal(GraphMappingFailureReason.ContextCapture, error.Reason);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void EFPropertyComponentGenericTypeMustMatchTheExistingShadowProperty()
    {
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => MappingDefinitions.ConfigureShadowComponents(
            model,
            wrongMappedType: true));

        var error = Assert.Throws<GraphMappingException>(() => context.Model);

        Assert.Equal(GraphMappingFailureReason.CanonicalKeyTypeMismatch, error.Reason);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void CompositePartsRejectArbitraryCallsDynamicNamesWrongTargetsAndCanonicalEFPropertyCalls()
    {
        var key = GraphKey.Components(
            (ResourceKey value) => new
            {
                value.Kind,
                value.LocalId,
            },
            parts => new ResourceKey(parts.Kind, parts.LocalId));

        var model = new ModelBuilder();

        var errors = new[]
        {
            Record.Exception(() => model.HasGraph<ScimGraph>(graph => graph.Nodes<ResourceRow>(node => node
                .HasNodeKey(
                    key,
                    row => new
                    {
                        Kind = ReadKind(row),
                        row.LocalId,
                    })))),
            Record.Exception(() => model.HasGraph<ScimGraph>(graph => graph.Nodes<ResourceRow>(node => node
                .HasNodeKey(
                    key,
                    row => new
                    {
                        Kind = EF.Property<byte>(row, row.SourceId.ToString()),
                        row.LocalId,
                    })))),
            Record.Exception(() => model.HasGraph<ScimGraph>(graph => graph.Nodes<ResourceRow>(node => node
                .HasNodeKey(
                    key,
                    row => new
                    {
                        Kind = EF.Property<byte>(new ResourceRow(), "Kind"),
                        row.LocalId,
                    })))),
            Record.Exception(() => GraphKey.Components(
                (ResourceKey value) => new
                {
                    Kind = EF.Property<byte>(value, "Kind"),
                    value.LocalId,
                },
                parts => new ResourceKey(parts.Kind, parts.LocalId))),
            Record.Exception(() => GraphKey.Components(
                (ResourceKey value) => new
                {
                    value.Kind,
                    value.LocalId,
                },
                parts => new ResourceKey(EF.Property<byte>(parts, "Kind"), parts.LocalId))),
        };

        Assert.Equal(5, errors.Length);
        Assert.All(errors, error => Assert.IsType<ArgumentException>(error));
        Assert.Empty(model.Model.GetEntityTypes());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EndpointNavigationRejectsNativeFKsThatMapADifferentGraphScope(
        bool targetEndpoint
    )
    {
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

        var error = Assert.Throws<GraphMappingException>(() => context.Model);

        Assert.Equal(GraphMappingFailureReason.EndpointIdentityMismatch, error.Reason);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void MistypedEFPropertyComponentIsRejectedWithoutCreatingAShadowProperty()
    {
        ModelBuilder? host = null;
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            host = model;
            MappingDefinitions.ConfigureShadowComponents(model, mistypedPart: true);
        });

        var error = Assert.Throws<GraphMappingException>(() => context.Model);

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
    public void OwnedRowFilterReadsDoNotSupplyRequiredCreationFieldsButHostDefaultsDo(
        bool hostDefault
    )
    {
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

        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => context.Graph<RouteGraph>());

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
    public void GraphSourceExpressionsRejectCapturedContexts()
    {
        using var fixture = new OfflineModelFixture();
        using var captured = fixture.Create(MappingDefinitions.ConfigureBasic);
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph.Nodes<BasicNode>(node =>
                node.WhereSource(row => row.TenantId == captured.TenantId)));
        });

        var error = Assert.Throws<GraphMappingException>(() => context.Model);

        Assert.Equal(GraphMappingFailureReason.ContextCapture, error.Reason);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GraphSourceExpressionsRejectCapturedModelBuildersWithoutAContextCapture()
    {
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(static model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph.Nodes<BasicNode>(node => node
                .WhereSource(row => row.IsActive && model.Model.FindEntityType(typeof(BasicNode)) != null)));
        });

        var error = Assert.Throws<GraphMappingException>(() => context.Model);

        Assert.Equal(GraphMappingFailureReason.ContextCapture, error.Reason);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("missing-kind", GraphMappingFailureReason.InvalidModel)]
    [InlineData("protected-key", GraphMappingFailureReason.ProtectedWrite)]
    [InlineData("host-proof-table", GraphMappingFailureReason.SchemaConflict)]
    [InlineData("shared-proof-table", GraphMappingFailureReason.SchemaConflict)]
    public void InvalidStructuralWriteAndPrivateTableContractsAreRejected(
        string variant,
        GraphMappingFailureReason expected
    )
    {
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

        var error = Assert.Throws<GraphMappingException>(() => context.Model);

        Assert.Equal(expected, error.Reason);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("canonical", "GX-MODEL-CANON")]
    [InlineData("private-conflict", "GX-PRIVATE-CONFLICT")]
    [InlineData("private-incomplete", "GX-PRIVATE-INCOMPLETE")]
    public void CompileValidDeclarationsFailDistinguishedMappingInvariantsBeforeIO(
        string variant,
        string expectedCode
    )
    {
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

        var error = Assert.Throws<GraphMappingException>(() => context.Model);

        Assert.Equal(expectedCode, error.DiagnosticCode);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void RepeatedIdenticalRolesAreIdempotentAndConflictingRolesAreRejected()
    {
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            MappingDefinitions.DeclareBasic(model);
            Assert.Throws<InvalidOperationException>(() => model.HasGraph<BasicGraph>(graph =>
                graph.Nodes<BasicNode>(node => node.HasNodeKey(row => row.StorageId))));

            Assert.Throws<InvalidOperationException>(() => model.HasGraph<BasicGraph>(graph => graph.IsUndirected()));
        });

        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);

        Assert.Equal(3, descriptor.Sources.Count);
        Assert.Equal(
            "Id",
            OfflineModelFixture
                .Source<BasicNode>(descriptor)
                .Key!
                .Properties
                .Single()
                .Name);

        Assert.Equal(GraphKind.Directed, descriptor.Kind);
    }

    [Fact]
    public void FailedCallbackKeepsPriorNestedDataAndCostDeclarations()
    {
        var note = new GraphData<string?>("note");
        var cost = GraphCosts.Int64("hop");
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph.Edges<BasicEdge>(edge => edge
                .HasData(note, data => data.Value(row => row.Note))
                .Costs(cost, value => value.Constant(1))));

            Assert.Throws<CallbackFailure>(() => model.HasGraph<BasicGraph>(graph =>
            {
                graph.Edges<BasicEdge>(edge => edge
                    .HasData(note, data => data.SetConstant(row => row.Kind, EdgeKind.Directed))
                    .Costs(GraphCosts.Int64("new-cost"), value => value.Constant(5)));

                graph.Nodes<BasicNode>(node => node.WhereSource(row => row.IsActive));
                throw new CallbackFailure();
            }));
        });

        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var edge = OfflineModelFixture.Source<BasicEdge>(descriptor);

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
    public void NamedPropertyConfiguredAfterDeclarationIsResolvedAtFinalization()
    {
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

        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);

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
    public void MistypedNamedRoleIsRejectedWithoutCreatingAProperty()
    {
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

        var error = Assert.Throws<GraphMappingException>(() => context.Model);

        Assert.Equal(GraphMappingFailureReason.UnmappedProperty, error.Reason);
        Assert.Null(
            host!.Model
                .FindEntityType(typeof(BasicNode))!
                .FindProperty("NdoeId"));
    }

    [Fact]
    public void ComponentShapesSupportScalarAnonymousRecordAndTupleWithoutRunningConstructors()
    {
        var scalar = GraphKey.Components((PersonId key) => key.Value, value => new PersonId(value));
        var anonymous = GraphKey.Components(
            (ResourceKey key) => new
            {
                key.Kind,
                key.LocalId,
            },
            parts => new ResourceKey(parts.Kind, parts.LocalId));

        var record = GraphKey.Components(
            (ResourceKey key) => new ResourceParts(key.Kind, key.LocalId),
            parts => new ResourceKey(parts.Kind, parts.LocalId));

        var tuple = GraphKey.Components(
            (ResourceKey key) => new ValueTuple<byte, long>(key.Kind, key.LocalId),
            parts => new ResourceKey(parts.Item1, parts.Item2));

        var throwing = GraphKey.Components(
            (ResourceKey key) => new ThrowingParts(key.Kind, key.LocalId),
            parts => new ResourceKey(parts.Kind, parts.LocalId));

        Assert.NotNull(scalar);
        Assert.NotNull(anonymous);
        Assert.NotNull(record);
        Assert.NotNull(tuple);
        Assert.NotNull(throwing);
    }

    /// <summary>Rejects case-folded member ambiguity before any component constructor can execute.</summary>
    [Fact]
    public void CaseInsensitiveConstructorBindingRequiresOneReadableMember()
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

    [Fact]
    public void ComponentShapesRejectDuplicateMissingAndAmbiguousParts()
    {
        var duplicateError = Assert.Throws<ArgumentException>(() => GraphKey.Components(
            (ScopeKey key) => new
            {
                First = key.TenantId,
                Second = key.TenantId,
            },
            parts => new ScopeKey(parts.First, parts.Second)));

        var missingError = Assert.Throws<ArgumentException>(() => GraphKey.Components(
            (ScopeKey key) => new
            {
                key.TenantId,
                key.SourceId,
            },
            parts => new ScopeKey(parts.TenantId, parts.TenantId)));

        var ambiguousError = Assert.Throws<ArgumentException>(() => GraphKey.Components(
            (ResourceKey key) => new AmbiguousParts(key.Kind, key.LocalId),
            parts => new ResourceKey(parts.Kind, parts.LocalId)));

        Assert.Contains("repeat", duplicateError.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("duplicate", missingError.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ambiguous", ambiguousError.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void NonnegativeConstantsRejectNegativeValuesWhileSignedCostsAcceptThem()
    {
        var model = new ModelBuilder();

        var costError = Assert.Throws<GraphCostContractException>(() => model.HasGraph<BasicGraph>(graph =>
            graph.Edges<BasicEdge>(edge => edge.Costs(GraphCosts.Int64("negative"), cost => cost.Constant(-1)))));

        var durationError = Assert.Throws<GraphDurationException>(() => model.HasGraph<BasicGraph>(graph =>
            graph.Edges<BasicEdge>(edge => edge.Durations(
                new GraphDurations("negative"),
                duration => duration.Constant(TimeSpan.FromTicks(-1))))));

        var signed = model.HasGraph<BasicGraph>(graph => graph.Edges<BasicEdge>(edge => edge
            .Costs(GraphCosts.SignedInt64("signed-long"), cost => cost.Constant(-1))
            .Costs(GraphCosts.SignedDecimal("signed-decimal"), cost => cost.Constant(-0.5m))));

        Assert.Equal(GraphCostFailureReason.NegativeValue, costError.CostReason);
        Assert.Equal(GraphDurationFailureReason.NegativeDuration, durationError.DurationReason);
        Assert.Same(model, signed);
    }

    private static byte ReadKind(
        ResourceRow row
    ) => row.Kind;

    private sealed class CallbackFailure : Exception { }

    private sealed record ResourceParts(
        byte Kind,
        long LocalId
    );

    /// <summary>Supplies two type-compatible public members differing only in ordinal casing.</summary>
    private sealed class CaseFoldAmbiguousParts
    {
        public CaseFoldAmbiguousParts(
            Guid id
        )
        {
            throw new InvalidOperationException("The ambiguous component constructor must not execute.");
        }

        public Guid Id { get; }
        public Guid ID { get; }
    }

    private sealed class ThrowingParts
    {
        public ThrowingParts(
            byte kind,
            long localId
        )
        {
            throw new InvalidOperationException("Component constructor was executed during declaration.");
        }

        public byte Kind { get; }
        public long LocalId { get; }
    }

    private class BaseParts
    {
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
