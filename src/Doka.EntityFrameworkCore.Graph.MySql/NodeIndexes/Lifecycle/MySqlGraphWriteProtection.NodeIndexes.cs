namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWriteProtection
{
    // WHY: This is an identity token whose owner type differs per caller; it is only compared by reference.
    /// <summary>Protects source populations without requiring or creating an adjacency generation.</summary>
    internal static ValueTask<MySqlGraphWriteProtection> NodeIndexAsync(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphInstanceKey graphKey,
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
