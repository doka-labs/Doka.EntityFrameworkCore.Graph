namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes verified restoration without granting further native mutation authority.</summary>
internal enum GraphRelationalMutationReconciliation
{
    /// <summary>No protected state was touched and retained protection was verified.</summary>
    NoTouchedState,

    /// <summary>Actual retained before-images restore the complete failed prefix.</summary>
    ProtectedPrefixRestored,

    /// <summary>Complete restoration or protection could not be established.</summary>
    Unverified,

    /// <summary>Qualified command-origin and fresh native evidence prove whole-Host abort.</summary>
    NativeHostAborted,
}
