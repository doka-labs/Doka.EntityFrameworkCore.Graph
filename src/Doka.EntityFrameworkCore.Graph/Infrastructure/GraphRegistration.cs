namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Answers read-only questions about the graph registration of context options.</summary>
[PublicAPI]
public static class GraphRegistration
{
    /// <summary>Determines whether a Graph provider adapter registered graphs through <c>UseGraphs</c>.</summary>
    /// <param name="options">The context options to inspect.</param>
    /// <returns>
    /// <see langword="true" /> when the options carry the graph registration; otherwise <see langword="false" />.
    /// </returns>
    /// <remarks>
    /// The answer covers only the registration. It does not establish that the provider, the model or the
    /// database are qualified for graphs; model finalization and graph access still validate those.
    /// The method builds no model, opens no connection, resolves no service and has no side effects.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is null.</exception>
    public static bool IsGraphRegistered(
        IDbContextOptions options
    )
    {
        ArgumentNullException.ThrowIfNull(options);

        return options.FindExtension<GraphOptionsExtension>() is not null;
    }
}
