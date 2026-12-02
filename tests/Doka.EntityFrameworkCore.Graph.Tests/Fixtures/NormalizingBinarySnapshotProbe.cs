namespace Doka.EntityFrameworkCore.Graph.Tests;

public static class NormalizingBinarySnapshotProbe
{
    private static int s_calls;

    public static int Calls => Volatile.Read(ref s_calls);
    public static void Reset() => Interlocked.Exchange(ref s_calls, 0);

    public static byte[]? Snapshot(
        byte[]? value
    )
    {
        if (value is null)
        {
            return null;
        }

        Interlocked.Increment(ref s_calls);

        return [value[0]];
    }
}
