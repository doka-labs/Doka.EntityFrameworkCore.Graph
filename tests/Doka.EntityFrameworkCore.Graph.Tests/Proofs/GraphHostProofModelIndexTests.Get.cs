namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofModelIndexTests
{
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
}
