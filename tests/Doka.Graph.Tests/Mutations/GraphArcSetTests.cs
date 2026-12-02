namespace Doka.Graph.Tests;

/// <summary>Checks complete original-edge orientations and the shared structural validation boundary.</summary>
public sealed partial class GraphArcSetTests
{
    /// <summary>Counts equality evaluation and fails unexpected hashing without adding ordering semantics.</summary>
    private sealed class CountingComparer : IEqualityComparer<string>
    {
        private readonly Exception? _failure;
        private readonly bool _isSelf;

        internal CountingComparer(
            bool isSelf = false,
            Exception? failure = null
        )
        {
            _isSelf = isSelf;
            _failure = failure;
        }

        internal int EqualsCalls { get; private set; }

        internal int HashCalls { get; private set; }

        internal string? LastSource { get; private set; }

        internal string? LastTarget { get; private set; }

        public bool Equals(
            string? x,
            string? y
        )
        {
            EqualsCalls++;
            LastSource = x;
            LastTarget = y;

            if (_failure is not null)
            {
                throw _failure;
            }

            return _isSelf;
        }

        public int GetHashCode(
            string obj
        )
        {
            HashCalls++;
            throw new InvalidOperationException("Structural validation must not hash an endpoint.");
        }
    }

    private readonly record struct ResourceKey(
        string Kind,
        int Id
    );

    /// <summary>Qualifies the whole key; equal local IDs in different resource kinds remain distinct.</summary>
    private sealed class ResourceComparer : IEqualityComparer<ResourceKey>
    {
        internal int EqualsCalls { get; private set; }

        public bool Equals(
            ResourceKey x,
            ResourceKey y
        )
        {
            EqualsCalls++;

            return StringComparer.OrdinalIgnoreCase.Equals(x.Kind, y.Kind) && x.Id == y.Id;
        }

        public int GetHashCode(
            ResourceKey obj
        ) => throw new InvalidOperationException("Structural validation must not hash a resource key.");
    }
}
