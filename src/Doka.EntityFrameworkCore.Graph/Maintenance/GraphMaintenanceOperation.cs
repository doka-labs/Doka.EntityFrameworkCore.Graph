namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Selects a maintenance operation for metadata-only capability inspection.</summary>
[PublicAPI]
public enum GraphMaintenanceOperation
{
    /// <summary>Inspects graph validity for the requested configured areas.</summary>
    Validate,

    /// <summary>Previews the default write-paused rebuild.</summary>
    PlanRebuild,

    /// <summary>Previews the separately qualified online rebuild.</summary>
    PlanOnlineRebuild,

    /// <summary>Executes the default write-paused rebuild.</summary>
    Rebuild,

    /// <summary>Explicitly initializes selected private proof owners for complete existing state.</summary>
    InitializePrivateProofs,

    /// <summary>Executes explicit Host capture, build, activation and cleanup phases.</summary>
    RebuildOnline,

    /// <summary>Reads current durable online recovery needs without modifying state.</summary>
    InspectOnlineRebuild,

    /// <summary>Explicitly aborts incomplete capture or cleans a committed replacement.</summary>
    RecoverOnlineRebuild,
}
