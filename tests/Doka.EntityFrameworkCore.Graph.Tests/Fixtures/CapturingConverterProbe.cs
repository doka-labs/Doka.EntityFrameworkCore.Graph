namespace Doka.EntityFrameworkCore.Graph.Tests;

public static class CapturingConverterProbe
{
    // WHY: The static model callback that reads this probe is shared by every test in the process and receives no test
    // context; AsyncLocal scopes the probe to the current test's asynchronous flow.
    public static readonly AsyncLocal<MappingCaptureProbe?> Current = new();
}
