namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWriteProtection
{
    /// <summary>Protects source populations without requiring or creating an adjacency generation.</summary>
    internal static ValueTask<MySqlGraphWriteProtection> NodeIndexAsync(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        object graphKey,
        object operation,
        MySqlGraphNativeProofGuard? sourceGuard,
        CancellationToken cancellationToken
    ) => CreateAsync(
        frame,
        binding,
        graphKey,
        operation,
        AcquisitionKind.Inspection,
        cancellationToken,
        sourceGuard);
}
