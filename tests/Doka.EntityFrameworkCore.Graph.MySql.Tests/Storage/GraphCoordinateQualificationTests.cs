namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Qualifies workspace coordinates of a key family against declared and actual native text domains.</summary>
public sealed partial class GraphCoordinateQualificationTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphCoordinateQualificationTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>A declared binary collation that every family column still has is the qualified domain.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task QualifyWorkspaceCoordinateAsync_DeclaredCollation_ReturnsTheDeclaredNativeDomain(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var run = await OpenAsync(
            target,
            NativeGraphDefinitions.ConfigureComposite,
            null,
            cancellationToken);

        // Act
        var facts = await run.Session.QualifyWorkspaceCoordinateAsync(
            run.Binding.Descriptor,
            run.LocalComponent,
            cancellationToken);

        // Assert
        Assert.Equal("utf8mb4_bin", facts.Collation);
        Assert.Equal("utf8mb4", facts.CharacterSet?.Value);
    }

    /// <summary>
    /// When every family column drifted to another collation than the model declares, qualification rejects the
    /// domain instead of comparing keys under the drifted collation.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task QualifyWorkspaceCoordinateAsync_DriftedFromTheDeclaredCollation_RejectsTheDomain(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var run = await OpenAsync(
            target,
            NativeGraphDefinitions.ConfigureComposite,
            """
            ALTER TABLE `CompositeNodes` MODIFY `Local` varchar(64) COLLATE utf8mb4_unicode_ci NOT NULL;
            ALTER TABLE `CompositeEdges`
                MODIFY `FromLocal` varchar(64) COLLATE utf8mb4_unicode_ci NOT NULL,
                MODIFY `ToLocal` varchar(64) COLLATE utf8mb4_unicode_ci NOT NULL;
            """,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () => await run.Session.QualifyWorkspaceCoordinateAsync(
            run.Binding.Descriptor,
            run.LocalComponent,
            cancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);
    }

    /// <summary>A literal integer key member qualifies with the integer domain that its columns share.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task QualifyWorkspaceCoordinateAsync_LiteralIntegerMember_QualifiesWithTheColumnsIntegerDomain(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var run = await OpenAsync(target, ConfigureLiteralKind, null, cancellationToken);

        // Act
        var facts = await run.Session.QualifyWorkspaceCoordinateAsync(
            run.Binding.Descriptor,
            run.KindComponent,
            cancellationToken);

        // Assert
        Assert.Equal("int", facts.ColumnType);
        Assert.Null(facts.Collation);
    }

    /// <summary>
    /// A literal integer key member is rejected when its family columns were widened to another integer type, because
    /// the literal's domain no longer matches them.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task QualifyWorkspaceCoordinateAsync_LiteralIntegerMemberWithWidenedColumns_RejectsTheDomain(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var run = await OpenAsync(
            target,
            ConfigureLiteralKind,
            """
            ALTER TABLE `CompositeNodes` MODIFY `Kind` bigint NOT NULL;
            ALTER TABLE `CompositeEdges` MODIFY `FromKind` bigint NOT NULL, MODIFY `ToKind` bigint NOT NULL;
            """,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () => await run.Session.QualifyWorkspaceCoordinateAsync(
            run.Binding.Descriptor,
            run.KindComponent,
            cancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);
    }
}
