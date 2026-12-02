namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class MappingCaptureProbe
{
    // WHY: The field keyword would drop readonly; a get-only class property gets a mutable backing field.
    // ReSharper disable once ReplaceWithFieldKeyword
    private readonly MappingContext _context;

    public MappingCaptureProbe(
        MappingContext context
    )
    {
        _context = context;
    }

    public int GetterCalls { get; private set; }
    public int SnapshotCalls { get; private set; }

    public MappingContext Context
    {
        get
        {
            GetterCalls++;

            return _context;
        }
    }

    public string? Snapshot(
        string? value
    )
    {
        SnapshotCalls++;

        return value;
    }

    public long SnapshotKey(
        long value
    )
    {
        SnapshotCalls++;

        return value;
    }
}
