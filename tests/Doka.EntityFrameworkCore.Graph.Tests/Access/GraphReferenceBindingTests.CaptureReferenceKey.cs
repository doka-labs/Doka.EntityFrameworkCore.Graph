namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphReferenceBindingTests
{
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
}
