namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

/// <summary>Retains data-only correctness and work evidence outside the measured native operation.</summary>
internal sealed record NativeMaintenanceQualification(
    int SavedRows,
    int ActiveRows,
    int InterceptedCommands,
    long? DriverExecuteActivities,
    long PeakRetained,
    long RemainingRetained,
    long ExaminedWork,
    bool Valid
);
