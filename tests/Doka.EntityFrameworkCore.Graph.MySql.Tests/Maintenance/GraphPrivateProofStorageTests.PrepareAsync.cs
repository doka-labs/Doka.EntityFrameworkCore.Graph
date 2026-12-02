namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateProofStorageTests
{
    private static async Task PrepareAsync(
        DbCommand command,
        CancellationToken cancellationToken
    )
    {
        await command.PrepareAsync(cancellationToken);

        if (command is not MySqlCommand { IsPrepared: true })
        {
            throw new InvalidOperationException("The native probe command must run as a server-prepared statement.");
        }
    }

    private static void AssertHostInspectionAccepted(
        HostInspection inspection,
        Exception? failure
    )
    {
        Assert.True(failure is null, inspection.Evidence(failure));
        AssertHostInspectionState(inspection);
    }

    private static void AssertHostInspectionRejected(
        HostInspection inspection,
        Exception? failure,
        IReadOnlyCollection<GraphQueryFailureReason> reasons
    )
    {
        Assert.True(
            failure is GraphQueryException query && reasons.Contains(query.Reason),
            inspection.Evidence(failure));

        AssertHostInspectionState(inspection);
    }

    private static void AssertHostInspectionState(
        HostInspection inspection
    )
    {
        if (inspection.Enforcement is { } enforcement)
        {
            AssertHostCheckEnforcement(enforcement);
        }

        if (inspection.ExpectedCheck is { } expectedCheck)
        {
            Assert.Contains(
                expectedCheck,
                inspection
                    .Definition
                    .Descriptor
                    .StorageChecks
                    .Single(check => check.EntityName == inspection.Binding.Source.Metadata.Name)
                    .Sql);
        }

        Assert.DoesNotContain(
            inspection.Database.Probe.Commands,
            command =>
                command.Sql.StartsWith("INSERT ", StringComparison.Ordinal)
                || command.Sql.StartsWith("UPDATE ", StringComparison.Ordinal)
                || command.Sql.StartsWith("DELETE ", StringComparison.Ordinal));

        Assert.Empty(inspection.Context.ChangeTracker.Entries());
        Assert.Equal(0, inspection.Database.Probe.OpenReaders);
        Assert.Equal(0, inspection.Database.Probe.HostConstructions);
        Assert.Equal(0, inspection.Database.Probe.HostMaterializations);
    }

    private static void AssertHostCheckEnforcement(
        HostCheckEnforcement enforcement
    )
    {
        Assert.Null(enforcement.Accepted);
        Assert.Equal(
            enforcement.ExpectedError,
            Assert.IsType<MySqlException>(enforcement.Rejected)
                .Number);

        Assert.Equal(Convert.ToHexString(Encoding.UTF8.GetBytes(enforcement.RejectedValue)), enforcement.StoredCode);
        Assert.Equal(1L, enforcement.ProofRows);
    }

    /// <summary>Describes one Host inspection case; omitted values keep the ordinary Host CHECK and session.</summary>
    private sealed record HostInspectionCase(
        string Target,
        string Producer,
        string? ExpectedCheck = null,
        string? InstalledCheck = null,
        string? SqlMode = null,
        string? RejectedValue = null,
        string? InstallationSqlMode = null,
        bool DisableChecks = false
    );

    /// <summary>Holds the outcomes of the native CHECK probe arranged before the inspection.</summary>
    private sealed record HostCheckEnforcement(
        string RejectedValue,
        int ExpectedError,
        Exception? Accepted,
        Exception? Rejected,
        string? StoredCode,
        long ProofRows
    );
}
