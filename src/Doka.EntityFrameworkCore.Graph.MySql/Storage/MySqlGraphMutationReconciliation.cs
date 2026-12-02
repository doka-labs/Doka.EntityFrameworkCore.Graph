namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Reports actual protected-state reconciliation without granting forward mutation permission.</summary>
internal enum MySqlGraphMutationReconciliation
{
    /// <summary>No protected progress was touched; the producer verified its retained protection.</summary>
    NoTouchedState,

    /// <summary>Actual before-images and retained protection restore the complete failed prefix.</summary>
    ProtectedPrefixRestored,

    /// <summary>Complete restoration or protection could not be established.</summary>
    Unverified,

    /// <summary>
    /// A qualified recorded native command caused whole-Host abort; an error number alone is insufficient.
    /// </summary>
    NativeHostAborted,
}
