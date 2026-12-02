namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphReferenceBindingTests
{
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
}
