namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Qualifies read admission separately from shared-row mutation permission.</summary>
public sealed partial class SharedTableReadBasisTests
{
    // WHY: The static model callback that reads this probe is shared by every test in the process and receives no test
    // context; AsyncLocal scopes the probe to the current test's asynchronous flow.
    private static readonly AsyncLocal<Exception?> s_conversionFailure = new();

    // WHY: The static model callback that reads this probe is shared by every test in the process and receives no test
    // context; AsyncLocal scopes the probe to the current test's asynchronous flow.
    private static readonly AsyncLocal<PayloadCounter?> s_payloadReads = new();
    private readonly GraphDatabaseFixture _servers;

    /// <summary>Initializes the service with the borrowed Host context.</summary>
    /// <param name="servers">Owns isolated native databases for the selected profiles.</param>
    public SharedTableReadBasisTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }
}
