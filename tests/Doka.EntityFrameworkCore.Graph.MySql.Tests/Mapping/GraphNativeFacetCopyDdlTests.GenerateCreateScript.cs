namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeFacetCopyDdlTests
{
    /// <summary>Bare Doka receives no Graph registration or declaration and keeps each native facet singular.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void GenerateCreateScript_BareDokaFiniteAndBinaryFacets_GenerateWithoutGraph(
        string target,
        string profile
    )
    {
        // Arrange
        using var context = Create<NoGraph>(target, profile);

        // Act
        var script = context.Database.GenerateCreateScript();
        var model = context.GetService<IDesignTimeModel>()
            .Model;

        // Assert
        AssertFacetDeclarations(model);
        Assert.DoesNotContain("COLLATE utf8mb4_bin COLLATE", script, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);

        TestContext.Current.TestOutputHelper?.WriteLine(script);
    }

    /// <summary>Graph copies preserve native comparison without duplicate facets or binary collations.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void GenerateCreateScript_GraphOwnedFacetCopies_GenerateOneQualifiedNativeDomain(
        string target,
        string profile
    )
    {
        // Arrange
        using var context = Create<WithGraph>(target, profile);

        // Act
        var script = context.Database.GenerateCreateScript();
        var model = context.GetService<IDesignTimeModel>()
            .Model;

        // Assert
        AssertFacetDeclarations(model);
        Assert.DoesNotContain("COLLATE utf8mb4_bin COLLATE", script, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("CopyAdj", script, StringComparison.Ordinal);
        Assert.Contains("CopyWork", script, StringComparison.Ordinal);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);

        TestContext.Current.TestOutputHelper?.WriteLine(script);
    }

    /// <summary>An inline certificate cannot authorize a changed copied type or inline collation.</summary>
    [Theory]
    [MemberData(nameof(DeclarationDrifts))]
    public void GenerateCreateScript_ChangedCopiedNativeDeclaration_IsRejectedBeforeSchemaGeneration(
        string target,
        bool collation
    )
    {
        // Arrange
        using var transport = new MySqlConnection(UnopenedConnectionString);
        using var context = collation
            ? Create<ChangedCollation>(target, "enum", transport: transport)
            : Create<ChangedType>(target, "enum", transport: transport);

        s_currentDrift.Value = null;

        try
        {
            // Act
            // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            var failure = Record.Exception(() => context.Database.GenerateCreateScript());

            // Assert
            var probe = Assert.IsType<IFacetDriftProbe>(s_currentDrift.Value, exactMatch: false);
            Assert.True(probe.Triggered);
            Assert.True(probe.CaptureImmediatelyFollows);
            Assert.True(probe.CachedMappingPreserved);
            Assert.Equal("enum('A','B') CHARACTER SET utf8mb4 COLLATE utf8mb4_bin", probe.Before);
            Assert.Equal(
                collation
                    ? "enum('A','B') CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci"
                    : "varchar(8)",
                probe.After);

            Assert.Equal(
                GraphMappingFailureReason.InvalidManifest,
                Assert.IsType<GraphMappingException>(failure)
                    .Reason);

            Assert.Equal(ConnectionState.Closed, transport.State);
        }
        finally
        {
            s_currentDrift.Value = null;
        }
    }
}
