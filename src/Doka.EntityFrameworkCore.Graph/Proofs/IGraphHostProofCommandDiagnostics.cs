namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Exposes actual scoped composition for selected-save topology verification.</summary>
internal interface IGraphHostProofCommandDiagnostics : IRelationalCommandDiagnosticsLogger
{
    /// <summary>Gets the exact privately preserved original native command logger.</summary>
    IRelationalCommandDiagnosticsLogger Original { get; }

    /// <summary>Gets the same lazily resolved rental state as the preparation and execution wrappers.</summary>
    GraphHostProofScopeState State { get; }
}
