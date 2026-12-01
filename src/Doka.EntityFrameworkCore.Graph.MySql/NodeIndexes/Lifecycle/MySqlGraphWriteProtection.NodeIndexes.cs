namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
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
