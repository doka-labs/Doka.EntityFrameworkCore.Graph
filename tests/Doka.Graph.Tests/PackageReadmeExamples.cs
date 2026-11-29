namespace Doka.Graph.Tests;

/// <summary>The example of the Doka.Graph package README.</summary>
public static class PackageReadmeExamples
{
    /// <summary>Decides whether the Host transaction is still usable after a failed graph write.</summary>
    /// <param name="exception">The exception of the failed write.</param>
    /// <returns>True when Graph reports a usable Host transaction.</returns>
    public static bool CanContinue(
        Exception exception
    )
    {
        var failure = GraphFailures.Inspect(exception);

        return failure?.Disposition is GraphRollbackDisposition.NoRollbackNeededHostUsable
            or GraphRollbackDisposition.ScopeRolledBackHostUsable;
    }
}
