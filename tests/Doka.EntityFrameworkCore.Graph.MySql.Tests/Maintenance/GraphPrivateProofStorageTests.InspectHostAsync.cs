namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateProofStorageTests
{
    /// <summary>Reads all declared native facets without inventing future private writer requirements.</summary>
    [Theory]
    [MemberData(nameof(HostProducers))]
    public async Task InspectHostAsync_ReadQualification_PreservesUnrelatedDeclaredHostFields(
        string target,
        string producer
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var inspection = await ArrangeHostInspectionAsync(
            resources,
            new HostInspectionCase(target, producer),
            cancellationToken);

        using var observation = inspection.Database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => inspection.RequireAsync(cancellationToken));

        // Assert
        AssertHostInspectionAccepted(inspection, failure);
    }

    /// <summary>Includes an admitted Host CHECK outside the Graph literal predicate grammar.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task InspectHostAsync_DeclaredPrivateHost_CheckRetainsItsActualConstraintRepresentation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var inspection = await ArrangeHostInspectionAsync(
            resources,
            new HostInspectionCase(target, "check"),
            cancellationToken);

        using var observation = inspection.Database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => inspection.RequireAsync(cancellationToken));

        // Assert
        AssertHostInspectionAccepted(inspection, failure);
    }

    /// <summary>Accepts installed Host CHECK spellings whose tokens, literals and fields keep the declared
    /// semantics.</summary>
    [Theory]
    [MemberData(nameof(EquivalentHostCheckRepresentations))]
    public async Task InspectHostAsync_EquivalentHostCheckRepresentation_AcceptsTheInstalledCheck(
        string target,
        string expected,
        string installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var inspection = await ArrangeHostInspectionAsync(
            resources,
            new HostInspectionCase(target, "check", expected, installed),
            cancellationToken);

        using var observation = inspection.Database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => inspection.RequireAsync(cancellationToken));

        // Assert
        AssertHostInspectionAccepted(inspection, failure);
    }

    /// <summary>Rejects installed Host CHECK spellings that change a token, literal, field or executable
    /// comment.</summary>
    [Theory]
    [MemberData(nameof(ChangedHostCheckRepresentations))]
    public async Task InspectHostAsync_ChangedHostCheckRepresentation_RejectsTheInstalledCheck(
        string target,
        string expected,
        string installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var inspection = await ArrangeHostInspectionAsync(
            resources,
            new HostInspectionCase(target, "check", expected, installed),
            cancellationToken);

        using var observation = inspection.Database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => inspection.RequireAsync(cancellationToken));

        // Assert
        AssertHostInspectionRejected(
            inspection,
            failure,
            [GraphQueryFailureReason.UnsupportedCombination, GraphQueryFailureReason.QualificationUndetermined]);
    }

    /// <summary>Rejects disabled native checks even when their declared expressions remain installed.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task InspectHostAsync_InstalledPrivate_ChecksRequireActualNativeEnforcement(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var inspection = await ArrangeHostInspectionAsync(
            resources,
            new HostInspectionCase(
                target,
                "check",
                "`OwnerAddress0` <> 'blocked'",
                RejectedValue: "blocked",
                DisableChecks: true),
            cancellationToken);

        using var observation = inspection.Database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => inspection.RequireAsync(cancellationToken));

        // Assert
        AssertHostInspectionRejected(inspection, failure, [GraphQueryFailureReason.QualificationUndetermined]);
    }
}
