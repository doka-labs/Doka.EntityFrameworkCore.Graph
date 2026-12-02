namespace Doka.Graph.Tests;

/// <summary>Checks complete typed reference identity, qualified equality, and default-state boundaries.</summary>
public sealed partial class GraphReferenceTests
{
    private static GraphReferenceDomain Domain(
        int variant = 0
    ) => new(
        variant switch
        {
            1 => "other-definition",
            10 => "MEMBERSHIPS",
            _ => "memberships",
        },
        Address(variant));

    /// <summary>Supplies explicit independent coordinate changes without asking the production comparer.</summary>
    private static GraphStoreAddress Address(
        int variant = 0
    ) => variant switch
    {
        2 => new GraphStoreAddress(2, "provider", "tcp", "db", 3306, "graph"),
        3 => new GraphStoreAddress(1, "other-provider", "tcp", "db", 3306, "graph"),
        4 => new GraphStoreAddress(1, "provider", "socket", "db", 3306, "graph"),
        5 => new GraphStoreAddress(1, "provider", "tcp", "other-db", 3306, "graph"),
        6 => new GraphStoreAddress(1, "provider", "tcp", "db", 3307, "graph"),
        7 => new GraphStoreAddress(1, "provider", "tcp", "db", 3306, "other-graph"),
        8 => new GraphStoreAddress(1, "provider", "tcp", "DB", 3306, "graph"),
        9 => new GraphStoreAddress(1, "provider", "tcp", "db", null, "graph"),
        11 => new GraphStoreAddress(1, "provider", "tcp", "db", 3306, "GRAPH"),
        12 => new GraphStoreAddress(1, "provider", "TCP", "db", 3306, "graph"),
        13 => new GraphStoreAddress(1, "PROVIDER", "tcp", "db", 3306, "graph"),
        _ => new GraphStoreAddress(1, "provider", "tcp", "db", 3306, "graph"),
    };

    /// <summary>Detects accidental key equality or hashing before an incompatible graph domain is rejected.</summary>
    private sealed class ThrowingStringComparer : IEqualityComparer<string>
    {
        internal int EqualsCalls { get; private set; }
        internal int HashCalls { get; private set; }

        public bool Equals(
            string? x,
            string? y
        )
        {
            EqualsCalls++;
            throw new InvalidOperationException("An incompatible domain must reject before comparing keys.");
        }

        public int GetHashCode(
            string obj
        )
        {
            HashCalls++;
            throw new InvalidOperationException("Domain equality must not hash a key.");
        }
    }

    /// <summary>Forces a real collision to verify that hashes are never used as complete identity.</summary>
    private sealed class ConstantHashComparer : IEqualityComparer<int>
    {
        public bool Equals(
            int x,
            int y
        ) => x == y;

        public int GetHashCode(
            int obj
        ) => 0;
    }
}
