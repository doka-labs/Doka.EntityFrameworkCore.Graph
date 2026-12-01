namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Names durable online transitions independently of a disposable phase callback.</summary>
internal enum GraphOnlineRebuildStage : byte
{
    Capturing = 1,
    Built = 2,
    Activated = 3,
    Cleaned = 4,
    Aborted = 5,
    Cleaning = 6,
}
