namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class GraphReferenceBindingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SameExpression_ComparisonProof_EquatesOnlyTheImplicitAndExplicitReferenceReceiverUpcast(
        bool equality
    )
    {
        // Arrange
        var first = Expression.Parameter(typeof(string), "first");
        var second = Expression.Parameter(typeof(string), "second");
        var method = typeof(object).GetMethod(
            equality
                ? nameof(object.Equals)
                : nameof(GetHashCode),
            equality
                ? [typeof(object)]
                : Type.EmptyTypes)!;

        Expression[] arguments = equality
            ? [second]
            : [];

        ParameterExpression[] parameters = equality
            ? [first, second]
            : [first];

        var implicitReceiver = Expression.Lambda(Expression.Call(first, method, arguments), parameters);
        var explicitReceiver = Expression.Lambda(
            Expression.Call(
                Expression.Convert(first, typeof(object)),
                method,
                arguments),
            parameters);

        // Act
        var same = GraphKeyComparisonDescriptor.SameExpression(implicitReceiver, explicitReceiver);

        // Assert
        Assert.True(same);
        Assert.False(
            ExpressionEqualityComparer.Instance.Equals(
                implicitReceiver,
                explicitReceiver));
    }

    [Fact]
    public void SameExpression_ComparisonProof_PreservesDifferentVirtualMethodDeclarations()
    {
        // Arrange
        var value = Expression.Parameter(typeof(string), "value");
        var baseMethod = typeof(object).GetMethod(nameof(GetHashCode), Type.EmptyTypes)!;
        var overrideMethod = typeof(string).GetMethod(nameof(GetHashCode), Type.EmptyTypes)!;
        var first = Expression.Lambda(Expression.Call(value, baseMethod), value);
        var second = Expression.Lambda(Expression.Call(value, overrideMethod), value);

        // Act
        var same = GraphKeyComparisonDescriptor.SameExpression(first, second);

        // Assert
        Assert.NotEqual(baseMethod, overrideMethod);
        Assert.False(same);
    }

    [Fact]
    public void SameExpression_ComparisonProof_PreservesBoxing()
    {
        // Arrange
        var value = Expression.Parameter(typeof(int), "value");
        var method = typeof(object).GetMethod(nameof(GetHashCode), Type.EmptyTypes)!;
        var first = Expression.Lambda(Expression.Call(value, method), value);
        var second = Expression.Lambda(Expression.Call(Expression.Convert(value, typeof(object)), method), value);

        // Act
        var same = GraphKeyComparisonDescriptor.SameExpression(first, second);

        // Assert
        Assert.False(same);
    }

    [Fact]
    public void SameExpression_ComparisonProof_PreservesDowncasts()
    {
        // Arrange
        var value = Expression.Parameter(typeof(object), "value");
        var method = typeof(object).GetMethod(nameof(GetHashCode), Type.EmptyTypes)!;
        var first = Expression.Lambda(Expression.Call(value, method), value);
        var second = Expression.Lambda(Expression.Call(Expression.Convert(value, typeof(string)), method), value);

        // Act
        var same = GraphKeyComparisonDescriptor.SameExpression(first, second);

        // Assert
        Assert.False(same);
    }

    [Fact]
    public void SameExpression_ComparisonProof_PreservesAUserDefinedConversion()
    {
        // Arrange
        var value = Expression.Parameter(typeof(ReferenceConversionSource), "value");
        var method = typeof(object).GetMethod(nameof(GetHashCode), Type.EmptyTypes)!;
        var conversion = Expression.Convert(value, typeof(ReferenceConversionTarget));
        var first = Expression.Lambda(Expression.Call(value, method), value);
        var second = Expression.Lambda(Expression.Call(conversion, method), value);

        // Act
        var same = GraphKeyComparisonDescriptor.SameExpression(first, second);

        // Assert
        Assert.NotNull(conversion.Method);
        Assert.False(same);
    }

    [Fact]
    public void SameExpression_ComparisonProof_PreservesMethodArgumentsWithoutReferenceConversionRewriting()
    {
        // Arrange
        var left = Expression.Parameter(typeof(string), "left");
        var right = Expression.Parameter(typeof(string), "right");
        var method = typeof(object).GetMethod(nameof(object.Equals), [typeof(object)])!;
        var first = Expression.Lambda(Expression.Call(left, method, right), left, right);
        var second = Expression.Lambda(
            Expression.Call(left, method, Expression.Convert(right, typeof(object))),
            left,
            right);

        // Act
        var same = GraphKeyComparisonDescriptor.SameExpression(first, second);

        // Assert
        Assert.False(same);
    }

    [Fact]
    public void EffectiveProviderType_AConfiguredConverter_ProvesProviderTypeBeforeConventionTypeMappingIsInitialized()
    {
        // Arrange
        var model = new ModelBuilder();
        model
            .Entity<ComparisonFirstPrincipal>()
            .HasKey(row => row.Id);

        var property = model
            .Entity<ComparisonFirstPrincipal>()
            .Property(row => row.Id)
            .HasConversion(value => value.Length, value => new string('x', value))
            .Metadata;

        property.SetProviderValueComparer(
            new ValueComparer<int>(
                (left, right) => left == right,
                value => value.GetHashCode(),
                value => value));

        // Act
        var provider = GraphKeyComparisonDescriptor.EffectiveProviderType(property);
        var comparer = GraphKeyComparisonDescriptor.ResolveComparer(
            GraphKeyComparisonChannel.Provider,
            (IProperty)property,
            (IProperty)property);

        // Assert
        Assert.Null(property.FindTypeMapping());
        Assert.Equal(typeof(int), provider);
        Assert.Equal(typeof(int), comparer.Type);
        Assert.True(comparer.Equals(3, 3));
    }

    [Fact]
    public void CaptureReferenceKey_TheNearestModelDeclaration_WinsOverADifferentAncestorModelComparison()
    {
        // Arrange
        var model = new ModelBuilder();
        model
            .Entity<ComparisonFirstPrincipal>()
            .HasKey(row => row.Id);

        model
            .Entity<ComparisonDependent>()
            .HasKey(row => row.Id);

        model
            .Entity<ComparisonDependent>()
            .HasOne<ComparisonFirstPrincipal>()
            .WithMany()
            .HasForeignKey(row => row.ScopeId);

        var property = (IConventionProperty)model
            .Entity<ComparisonDependent>()
            .Property(row => row.ScopeId)
            .Metadata;

        var principal = property.FindFirstPrincipal()!;
        principal.SetValueComparer(
            new ValueComparer<string>(
                (left, right) => StringComparer.OrdinalIgnoreCase.Equals(left, right),
                value => StringComparer.OrdinalIgnoreCase.GetHashCode(value),
                value => value));

        property.SetValueComparer(ExactTextComparer());

        // Act
        var comparison = CaptureReferenceKey(property)
            .Components[0].Comparison!;

        var comparer = comparison.ResolveComparer((IProperty)property);

        // Assert
        Assert.Equal(GraphKeyComparisonChannel.Model, comparison.Channel);
        Assert.Same(property, comparison.Declaration.Metadata);
        Assert.False(comparer.Equals("alpha", "ALPHA"));
    }

    [Fact]
    public void Validate_AvailableConventionEvidence_RejectsAFalseValidComparisonChannel()
    {
        // Arrange
        var model = new ModelBuilder();
        model
            .Entity<ComparisonFirstPrincipal>()
            .HasKey(row => row.Id);

        var property = (IConventionProperty)model
            .Entity<ComparisonFirstPrincipal>()
            .Property(row => row.Id)
            .Metadata;

        property.SetValueComparer(ExactTextComparer());
        var original = CaptureReferenceKey(property)
            .Components[0].Comparison!;

        var altered = new GraphKeyComparisonDescriptor(
            GraphKeyComparisonChannel.Provider,
            original.Declaration,
            original.ProviderType,
            original.EqualsExpression,
            original.HashExpression);

        // Act
        var error = Record.Exception(() => altered.Validate((IProperty)property));

        // Assert
        Assert.Equal(GraphKeyComparisonChannel.Model, original.Channel);
        Assert.Equal(
            GraphMappingFailureReason.InvalidManifest,
            Assert.IsType<GraphMappingException>(error)
                .Reason);
    }

    [Fact]
    public void Validate_AReachableAncestorWithIdenticalExpressions_CannotReplaceTheNearestDeclaration()
    {
        // Arrange
        var model = new ModelBuilder();
        model
            .Entity<ComparisonFirstPrincipal>()
            .HasKey(row => row.Id);

        model
            .Entity<ComparisonDependent>()
            .HasKey(row => row.Id);

        model
            .Entity<ComparisonDependent>()
            .HasOne<ComparisonFirstPrincipal>()
            .WithMany()
            .HasForeignKey(row => row.ScopeId);

        var property = (IConventionProperty)model
            .Entity<ComparisonDependent>()
            .Property(row => row.ScopeId)
            .Metadata;

        var principal = property.FindFirstPrincipal()!;
        principal.SetProviderValueComparer(ExactTextComparer());
        property.SetProviderValueComparer(ExactTextComparer());
        var original = CaptureReferenceKey(property)
            .Components[0].Comparison!;

        var ancestor = new GraphPropertyDescriptor((IProperty)principal, []);
        var altered = new GraphKeyComparisonDescriptor(
            original.Channel,
            ancestor,
            original.ProviderType,
            original.EqualsExpression,
            original.HashExpression);

        // Act
        var error = Record.Exception(() => altered.Validate((IProperty)property));

        // Assert
        Assert.Same(property, original.Declaration.Metadata);
        Assert.Equal(
            GraphMappingFailureReason.InvalidManifest,
            Assert.IsType<GraphMappingException>(error)
                .Reason);
    }

    [Fact]
    public void Validate_StrippedRuntimeMetadata_CannotReconstructAHistoricalChannelFromEqualEffectiveExpressions()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureText(model, true));
        var descriptor = context
            .Graph<TextReferenceGraph>()
            .InGraph("alpha")
            .Binding
            .Descriptor;

        var component = descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Instance)
            .GraphKey!.Components[0];

        var property = component.Property!.Metadata;
        var original = component.Comparison!;
        var effectiveOnly = new GraphKeyComparisonDescriptor(
            GraphKeyComparisonChannel.Provider,
            original.Declaration,
            original.ProviderType,
            original.EqualsExpression,
            original.HashExpression);

        // Act
        var error = Record.Exception(() => effectiveOnly.Validate(property));

        // Assert
        Assert.False(property is IConventionProperty);
        Assert.Equal(GraphKeyComparisonChannel.Model, original.Channel);

        // WHY: RuntimeProperty retains the effective contract but removes convention configuration
        // history. This proves only that narrower evidence, never that a historical channel was verified.
        Assert.Null(error);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CaptureReferenceKey_ComparisonProvenance_UsesTheFirstPrincipalInsteadOfAnUnselectedBranch(
        bool declareFirst
    )
    {
        // Arrange
        var model = new ModelBuilder();
        model
            .Entity<ComparisonFirstPrincipal>()
            .HasKey(row => row.Id);

        model
            .Entity<ComparisonOtherPrincipal>()
            .HasKey(row => row.Id);

        model
            .Entity<ComparisonDependent>()
            .HasKey(row => row.Id);

        model
            .Entity<ComparisonDependent>()
            .HasOne<ComparisonFirstPrincipal>()
            .WithMany()
            .HasForeignKey(row => row.ScopeId);

        model
            .Entity<ComparisonDependent>()
            .HasOne<ComparisonOtherPrincipal>()
            .WithMany()
            .HasForeignKey(row => row.ScopeId);

        var property = (IConventionProperty)model
            .Entity<ComparisonDependent>()
            .Property(row => row.ScopeId)
            .Metadata;

        var first = property.FindFirstPrincipal()!;
        var other = property
            .GetPrincipals()
            .Single(candidate => candidate != property && candidate != first);

        other.SetProviderValueComparer(ExactTextComparer());

        if (declareFirst)
        {
            first.SetProviderValueComparer(ExactTextComparer());
        }

        // Act
        var captured = CaptureReferenceKey(property);

        // Assert
        if (declareFirst)
        {
            var selected = Assert.IsType<GraphKeyComparisonDescriptor>(captured.Components[0].Comparison);
            Assert.Equal(first.DeclaringType.Name, selected.Declaration.EntityName);
            Assert.Equal(first.Name, selected.Declaration.Name);
        }
        else
        {
            Assert.Null(captured.Components[0].Comparison);
        }
    }

    [Fact]
    public void CaptureReferenceKey_AnInheritedProviderDeclaration_PrecedesALocalModelComparer()
    {
        // Arrange
        var model = new ModelBuilder();
        model
            .Entity<ComparisonFirstPrincipal>()
            .HasKey(row => row.Id);

        model
            .Entity<ComparisonDependent>()
            .HasKey(row => row.Id);

        model
            .Entity<ComparisonDependent>()
            .HasOne<ComparisonFirstPrincipal>()
            .WithMany()
            .HasForeignKey(row => row.ScopeId);

        var property = (IConventionProperty)model
            .Entity<ComparisonDependent>()
            .Property(row => row.ScopeId)
            .Metadata;

        property.SetValueComparer(
            new ValueComparer<string>(
                (left, right) => StringComparer.OrdinalIgnoreCase.Equals(left, right),
                value => StringComparer.OrdinalIgnoreCase.GetHashCode(value),
                value => value));

        var first = property.FindFirstPrincipal()!;
        first.SetProviderValueComparer(ExactTextComparer());

        // Act
        var captured = CaptureReferenceKey(property);

        // Assert
        var comparison = Assert.IsType<GraphKeyComparisonDescriptor>(captured.Components[0].Comparison);
        Assert.Equal(GraphKeyComparisonChannel.Provider, comparison.Channel);
        Assert.Equal(first.DeclaringType.Name, comparison.Declaration.EntityName);
        Assert.Equal(first.Name, comparison.Declaration.Name);
    }

    [Fact]
    public void CaptureReferenceKey_ASelfPrincipalWithoutADeclaration_DoesNotInventComparisonProvenance()
    {
        // Arrange
        var model = new ModelBuilder();
        model
            .Entity<ComparisonFirstPrincipal>()
            .HasKey(row => row.Id);

        model
            .Entity<ComparisonFirstPrincipal>()
            .HasOne<ComparisonFirstPrincipal>()
            .WithMany()
            .HasForeignKey(row => row.Id);

        var property = (IConventionProperty)model
            .Entity<ComparisonFirstPrincipal>()
            .Property(row => row.Id)
            .Metadata;

        // Act
        var captured = CaptureReferenceKey(property);

        // Assert
        Assert.Same(property, property.FindFirstPrincipal());
        Assert.Null(captured.Components[0].Comparison);
    }

    [Fact]
    public void CaptureReferenceKey_APrincipalCycleWithoutDeclarations_TerminatesWithoutAFalseContract()
    {
        // Arrange
        var model = new ModelBuilder();
        model
            .Entity<ComparisonFirstPrincipal>()
            .HasKey(row => row.Id);

        model
            .Entity<ComparisonOtherPrincipal>()
            .HasKey(row => row.Id);

        model
            .Entity<ComparisonFirstPrincipal>()
            .HasOne<ComparisonOtherPrincipal>()
            .WithMany()
            .HasForeignKey(row => row.Id);

        model
            .Entity<ComparisonOtherPrincipal>()
            .HasOne<ComparisonFirstPrincipal>()
            .WithMany()
            .HasForeignKey(row => row.Id);

        var property = (IConventionProperty)model
            .Entity<ComparisonFirstPrincipal>()
            .Property(row => row.Id)
            .Metadata;

        // Act
        var captured = CaptureReferenceKey(property);

        // Assert
        Assert.NotSame(property, property.FindFirstPrincipal());
        Assert.Same(property, property.FindFirstPrincipal()!.FindFirstPrincipal());
        Assert.Null(captured.Components[0].Comparison);
    }

    [Fact]
    public void NodeKey_OrdinaryUnicodeTextScope_AcceptsIdenticalProviderValuesWithoutDeclaringAliasEquality()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var first = fixture.Create(model => ConfigureText(model, false));
        using var second = fixture.Create(model => ConfigureText(model, false));
        var source = first
            .Graph<TextReferenceGraph>()
            .InGraph("alpha");

        var consumer = second
            .Graph<TextReferenceGraph>()
            .InGraph("alpha");

        var node = new NodeReference<string, long>(source.Reference, 17);

        // Act
        var actual = consumer.NodeKey(node);

        // Assert
        Assert.Equal(17, actual);
        Assert.Equal(source.Reference, consumer.Reference);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void NodeKey_ANonexactUndeclaredTextComparison_IsUnknownRatherThanAFalseForeignIdentity()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureText(model, false));
        var source = context
            .Graph<TextReferenceGraph>()
            .InGraph("alpha");

        var consumer = context
            .Graph<TextReferenceGraph>()
            .InGraph("ALPHA");

        var node = new NodeReference<string, long>(source.Reference, 17);

        // Act
        var error = Record.Exception(() => consumer.NodeKey(node));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("ALPHA", true)]
    [InlineData("beta", false)]
    public void NodeKey_ASameClrHostKeyComparer_IsConsumedOnTheActualProviderValues(
        string actual,
        bool same
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureText(model, true));
        var source = context
            .Graph<TextReferenceGraph>()
            .InGraph("alpha");

        var consumer = context
            .Graph<TextReferenceGraph>()
            .InGraph(actual);

        var node = new NodeReference<string, long>(source.Reference, 17);

        // Act
        var error = Record.Exception(() => consumer.NodeKey(node));

        // Assert
        if (same)
        {
            Assert.Null(error);
        }
        else
        {
            Assert.Equal(
                "reference",
                Assert.IsType<ArgumentException>(error)
                    .ParamName);
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void NodeKey_IndependentContexts_AcceptTheSameCompleteGraphWithoutOpeningConnections()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var first = fixture.Create(MappingDefinitions.ConfigureBasic);
        using var second = fixture.Create(MappingDefinitions.ConfigureBasic);
        var key = Guid.NewGuid();
        var source = first
            .Graph<BasicGraph>()
            .InGraph(key);

        var target = second
            .Graph<BasicGraph>()
            .InGraph(key);

        var node = new NodeReference<Guid, long>(source.Reference, 123);

        // Act
        var actual = target.NodeKey(node);

        // Assert
        Assert.Equal(123, actual);
        Assert.Equal(source.Reference, target.Reference);
        Assert.NotEqual(new GraphReference<Guid>(key), source.Reference);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("relative")]
    [InlineData("instance")]
    [InlineData("definition")]
    public void NodeKey_CheckedExtraction_RejectsAnIncompatibleGraphReference(
        string kind
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var first = fixture.Create(MappingDefinitions.ConfigureBasic);
        using var second = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);

            if (kind is "definition")
            {
                model.HasGraph<ForeignReferenceGraph>(graph =>
                {
                    graph.IsDirected();
                    graph.Instances<BasicScope>(instance => instance.HasGraphKey(row => row.Id));
                    graph.Nodes<BasicNode>(node => node
                        .HasGraphKey(row => row.GraphId)
                        .HasNodeKey(row => row.Id));

                    graph.Edges<BasicEdge>(edge => edge
                        .HasGraphKey(row => row.GraphId)
                        .HasSource(row => row.FromId)
                        .HasTarget(row => row.ToId));
                });
            }
        });

        var key = Guid.NewGuid();
        var scope = first
            .Graph<BasicGraph>()
            .InGraph(key);

        var other = kind switch
        {
            "relative" => new GraphReference<Guid>(key),
            "definition" => second
                .Graph<ForeignReferenceGraph>()
                .InGraph(key)
                .Reference,
            _ => second
                .Graph<BasicGraph>()
                .InGraph(Guid.NewGuid())
                .Reference,
        };

        var node = new NodeReference<Guid, long>(other, 5);

        // Act
        var error = Assert.Throws<ArgumentException>(() => scope.NodeKey(node));

        // Assert
        Assert.Equal("reference", error.ParamName);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void NodeKey_ExplicitKey_ReuseIsLocalAndDoesNotRecoverStrippedReferenceHistory()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var scope = context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty);

        var relative = new NodeReference<Guid, long>(new GraphReference<Guid>(Guid.NewGuid()), 31);
        var local = new NodeReference<Guid, long>(scope.Reference, relative.Key);

        // Act
        var key = scope.NodeKey(local);

        // Assert
        Assert.Equal(31, key);
        Assert.NotEqual(relative.Graph, local.Graph);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Structural_ClonedRequestScopes_RetainTheSameCompleteGraph()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var scope = context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty);

        var node = new NodeReference<Guid, long>(scope.Reference, 5);

        // Act
        var clone = scope.Structural();
        var actual = clone.NodeKey(node);

        // Assert
        Assert.Equal(5, actual);
        Assert.Equal(scope.Reference, clone.Reference);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void NodeKey_DefaultValueTypeNodeReference_RemainsRelativeAndCannotBypassTheDomainCheck()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var scope = context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty);

        // Act
        var error = Assert.Throws<ArgumentException>(() => scope.NodeKey(default));

        // Assert
        Assert.Equal("reference", error.ParamName);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void NodeKey_CheckedExtractionAfterDisposal_RejectsTheOriginalFacade()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var scope = context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty);

        var node = new NodeReference<Guid, long>(scope.Reference, 5);
        context.Dispose();

        // Act
        var error = Record.Exception(() => scope.NodeKey(node));

        // Assert
        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(error)
                .Code);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GraphReferenceBinding_Copied_CompleteNodeReferenceRemainsValidAfterTheProducingContextIsDisposed()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var scope = context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty);

        var node = new NodeReference<Guid, long>(scope.Reference, 5);
        context.Dispose();

        // Act
        var copiedError = Record.Exception(node.EnsureValid);

        // Assert
        Assert.Null(copiedError);
        Assert.Equal(5, node.Key);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    internal static void ConfigureText(
        ModelBuilder model,
        bool declared,
        bool adjacency = false
    )
    {
        model
            .Entity<TextReferenceInstance>()
            .ToTable("ReferenceTextInstances")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<TextReferenceNode>()
            .ToTable("ReferenceTextNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<TextReferenceEdge>()
            .ToTable("ReferenceTextEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        Configure(
            model
                .Entity<TextReferenceInstance>()
                .Property(row => row.Id));

        Configure(
            model
                .Entity<TextReferenceNode>()
                .Property(row => row.GraphId));

        Configure(
            model
                .Entity<TextReferenceEdge>()
                .Property(row => row.GraphId));

        model.HasGraph<TextReferenceGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<TextReferenceInstance>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<TextReferenceNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<TextReferenceEdge>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));

            if (adjacency)
            {
                graph.Adjacency(storage => storage.ToTables("ReferenceTextAdj"));
            }
        });

        void Configure(
            PropertyBuilder<string> property
        )
        {
            property
                .HasMaxLength(32)
                .UseCollation("utf8mb4_unicode_ci");

            if (declared)
            {
                // WHY: This is the existing Host EF comparison declaration for the test's ASCII keys,
                // not an assertion that OrdinalIgnoreCase emulates arbitrary Unicode collations.
                property.Metadata.SetValueComparer(
                    new ValueComparer<string>(
                        (left, right) => StringComparer.OrdinalIgnoreCase.Equals(left, right),
                        value => StringComparer.OrdinalIgnoreCase.GetHashCode(value),
                        value => value));
            }
        }
    }

    /// <summary>Exercises selected channels with an arbitrary custom comparer rather than an EF built-in.</summary>
    internal static void ConfigureSelectedTextComparison(
        ModelBuilder model,
        string profile
    )
    {
        ConfigureText(model, false);
        var converted = profile is "inherited-converted-provider";

        if (converted)
        {
            ConfigureConversion(
                model
                    .Entity<TextReferenceInstance>()
                    .Property(row => row.Id));

            ConfigureConversion(
                model
                    .Entity<TextReferenceNode>()
                    .Property(row => row.GraphId));

            ConfigureConversion(
                model
                    .Entity<TextReferenceEdge>()
                    .Property(row => row.GraphId));
        }

        Configure(
            model
                .Entity<TextReferenceInstance>()
                .Property(row => row.Id)
                .Metadata);

        if (profile is "inherited-model" or "inherited-provider" or "inherited-converted-provider")
        {
            model
                .Entity<TextReferenceNode>()
                .HasOne<TextReferenceInstance>()
                .WithMany()
                .HasForeignKey(row => row.GraphId);

            model
                .Entity<TextReferenceEdge>()
                .HasOne<TextReferenceInstance>()
                .WithMany()
                .HasForeignKey(row => row.GraphId);

            if (profile is "inherited-provider" or "inherited-converted-provider")
            {
                model
                    .Entity<TextReferenceNode>()
                    .Property(row => row.GraphId)
                    .Metadata
                    .SetValueComparer(ExactTextComparer());

                model
                    .Entity<TextReferenceEdge>()
                    .Property(row => row.GraphId)
                    .Metadata
                    .SetValueComparer(ExactTextComparer());
            }
        }
        else
        {
            Configure(
                model
                    .Entity<TextReferenceNode>()
                    .Property(row => row.GraphId)
                    .Metadata);

            Configure(
                model
                    .Entity<TextReferenceEdge>()
                    .Property(row => row.GraphId)
                    .Metadata);
        }

        void Configure(
            IMutableProperty property
        )
        {
            if (converted)
            {
                property.SetValueComparer(ExactTextComparer());

                // WHY: EF emits Enumerable calls as extension syntax; C# 14 can rebind those to
                // Span methods. Exact Host methods preserve BCL structural semantics and binding
                // without teaching Graph's comparison proof to accept a different actual method.
                property.SetProviderValueComparer(
                    new ValueComparer<byte[]>(
                        (left, right) => TextReferenceGraph.ProviderBytesEqual(left, right),
                        value => TextReferenceGraph.ProviderBytesHash(value),
                        value => (byte[])value.Clone()));

                return;
            }

            // WHY: The declared test domain uses trailing ASCII padding. TrimEnd is deliberately
            // a custom expression, so an EF built-in comparer cannot accidentally cover the test.
            var padding = new ValueComparer<string>(
                (left, right) => left == right
                    || (left != null
                        && right != null
                        && left.TrimEnd() == right.TrimEnd()),
                value => value
                    .TrimEnd()
                    .GetHashCode(),
                value => value);

            var provider = profile is "provider" or "inherited-provider";
            property.SetValueComparer(
                provider
                    ? ExactTextComparer()
                    : padding);

            if (provider)
            {
                property.SetProviderValueComparer(padding);
            }
        }

        static void ConfigureConversion(
            PropertyBuilder<string> property
        ) => property
            .HasConversion(value => Convert.FromHexString(value), value => Convert.ToHexString(value))
            .HasColumnType("varbinary(32)")
            .UseCollation(null);
    }

    private static ValueComparer<string> ExactTextComparer() => new(
        (left, right) => left == right,
        value => value.GetHashCode(),
        value => value);

    private static GraphKeyDescriptor CaptureReferenceKey(
        IConventionProperty property
    )
    {
        var parameter = Expression.Parameter(property.DeclaringType.ClrType, "row");
        var read = Expression.Lambda(Expression.Property(parameter, property.Name), parameter);
        var key = new GraphBoundKey(typeof(string), [property], [Array.Empty<string>()], Read: read);

        return GraphModelCompiler.CaptureKey(key, null, referenceKey: true)!;
    }

    /// <summary>Declares a separate definition over the same host source types.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ForeignReferenceGraph : GraphAccess<Guid, long>;

    private sealed class ReferenceConversionSource
    {
        /// <summary>Supplies an actual user-defined conversion node for the proof-only negative control.</summary>

        // WHY: A conversion operator takes its source; the test needs only the conversion node.
        // ReSharper disable UnusedParameter.Local
        public static implicit operator ReferenceConversionTarget(
            ReferenceConversionSource value
        ) => new();

        // ReSharper restore UnusedParameter.Local
    }

    private sealed class ReferenceConversionTarget;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ComparisonFirstPrincipal
    {
        public string Id { get; set; } = string.Empty;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ComparisonOtherPrincipal
    {
        public string Id { get; set; } = string.Empty;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ComparisonDependent
    {
        public long Id { get; set; }
        public string ScopeId { get; set; } = string.Empty;
    }

    /// <summary>Uses an ordinary Host string instance key with no Graph-specific comparer option.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TextReferenceGraph : GraphAccess<string, long>
    {
        /// <summary>Compares the complete provider bytes through an exact, generated-code-safe Host method.</summary>
        public static bool ProviderBytesEqual(
            byte[]? left,
            byte[]? right
        ) => StructuralComparisons.StructuralEqualityComparer.Equals(
            left,
            right);

        /// <summary>Hashes the same complete provider bytes used by the Host equality assertion.</summary>
        public static int ProviderBytesHash(
            byte[] value
        ) => StructuralComparisons.StructuralEqualityComparer.GetHashCode(value);
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TextReferenceInstance
    {
        public string Id { get; set; } = string.Empty;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TextReferenceNode
    {
        public long Id { get; set; }
        public string GraphId { get; set; } = string.Empty;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TextReferenceEdge
    {
        public long Id { get; set; }
        public string GraphId { get; set; } = string.Empty;
        public long FromId { get; set; }
        public long ToId { get; set; }
    }
}
