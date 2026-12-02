namespace Doka.EntityFrameworkCore.Graph.Tests;

public static class AmbiguousKnownTypeProbe
{
    // WHY: The static model callback that reads this probe is shared by every test in the process and receives no test
    // context; AsyncLocal scopes the probe to the current test's asynchronous flow.
    public static readonly AsyncLocal<Type?> Current = new();

    // WHY: GraphCompiledModelTests substitutes this member into generated model source.
    // ReSharper disable once UnusedMember.Global
    public static Type ClrType => Current.Value
        ?? throw new InvalidOperationException("The duplicate CLR identity probe was not configured.");
}
