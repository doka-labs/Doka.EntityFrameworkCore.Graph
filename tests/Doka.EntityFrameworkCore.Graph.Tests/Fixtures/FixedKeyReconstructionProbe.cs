namespace Doka.EntityFrameworkCore.Graph.Tests;

public static class FixedKeyReconstructionProbe
{
    private static int s_calls;

    public static int Calls => Volatile.Read(ref s_calls);
    public static void Reset() => Interlocked.Exchange(ref s_calls, 0);

    public static FamilyId FromProvider(
        Guid value
    )
    {
        Interlocked.Increment(ref s_calls);

        return new FamilyId(value);
    }
}
