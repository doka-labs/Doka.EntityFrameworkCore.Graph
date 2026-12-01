namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateProofLiteralDomainTests
{
    /// <summary>Uses native column equality as the oracle for accepted and rejected spelling classes.</summary>
    [Theory]
    [MemberData(nameof(Domains))]
    public async Task InspectAsync_SelectedConstant_CheckPreservesActualColumnComparisonDomain(
        string target,
        string charset,
        string collation,
        string sqlMode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var domain = await ArrangeDomainAsync(resources, target, charset, collation, sqlMode, cancellationToken);

        // Act
        var observations = await ObserveSpellingsAsync(domain, false, cancellationToken);

        // Assert
        AssertSpellings(domain, false, observations);
    }

    /// <summary>Preserves MariaDB's CHAR behavior and proves MySQL's persisted charset-loss counterexample.</summary>
    [Theory]
    [MemberData(nameof(Domains))]
    public async Task InspectAsync_ByteCharacterCandidate_ExposesActualNativeSerializationBehavior(
        string target,
        string charset,
        string collation,
        string sqlMode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var domain = await ArrangeDomainAsync(resources, target, charset, collation, sqlMode, cancellationToken);

        // Act
        var observations = await ObserveSpellingsAsync(domain, true, cancellationToken);

        // Assert
        AssertSpellings(domain, true, observations);

        if (!domain.MariaDb
            && charset is "latin1")
        {
            Assert.Contains(
                observations,
                observed => observed.Value == (char)0x0001 + "caf\u00e9"
                    && observed.Spelling == observed.Value
                    && observed is
                    {
                        Character: true,
                        Expected: true,
                        NativeCandidate: false,
                        Failure: MySqlException { Number: 3819 },
                        ProductFailure: null,
                    });
        }
    }
}
