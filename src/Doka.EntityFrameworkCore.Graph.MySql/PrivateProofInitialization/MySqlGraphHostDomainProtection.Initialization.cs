namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphHostDomainProtection
{
    /// <summary>Qualifies existing declared columns without creating an ordinary proof observation.</summary>
    internal static ValueTask RequireInitializationColumnsAsync(
        MySqlGraphMutationScope frame,
        IReadOnlyList<DomainRequest> requests,
        CancellationToken cancellationToken
    ) => RequireColumnsAsync(
        frame,
        requests
            .Select(request => new PreparedDomain(request))
            .ToArray(),
        cancellationToken);
}
