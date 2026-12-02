namespace Doka.Graph.Tests;

public sealed partial class GraphLabelReferenceMapTests
{
    private static GraphExecutionScope CreateScope(
        long maximum
    ) => new(
        new GraphQueryOptions { MaxRetainedSearchStates = maximum },
        timeProvider: null,
        observations: null,
        cancellationToken: TestContext.Current.CancellationToken);

    private static int Create(
        GraphSearchLabelArena<Payload> arena,
        int value
    )
    {
        var reservation = arena.Reserve();

        return arena.Commit(in reservation, new Payload(value));
    }

    private readonly record struct Payload(int Value);

    private readonly record struct Key(
        int Scope,
        string Local
    );

    private sealed class QualifiedComparer : IEqualityComparer<Key>
    {
        public bool Equals(
            Key first,
            Key second
        ) => first.Scope == second.Scope
            && StringComparer.OrdinalIgnoreCase.Equals(first.Local, second.Local);

        public int GetHashCode(
            Key key
        ) => key.Scope;
    }

    private sealed class PublicationComparer : IEqualityComparer<string>
    {
        private readonly Exception _failure;

        private int _at = -1;
        private int _calls;
        private Action? _observe;

        public PublicationComparer(
            Exception failure
        )
        {
            _failure = failure;
        }

        public bool Equals(
            string? first,
            string? second
        ) => StringComparer.Ordinal.Equals(first, second);

        public int GetHashCode(
            string value
        )
        {
            _calls++;

            if (_calls == _at)
            {
                _at = -1;

                if (_observe is { } observe)
                {
                    _observe = null;
                    observe();
                }
                else
                {
                    throw _failure;
                }
            }

            return StringComparer.Ordinal.GetHashCode(value);
        }

        internal void Arm(
            int relative
        ) => _at = _calls + relative;

        internal void Observe(
            int relative,
            Action observe
        )
        {
            _observe = observe;
            Arm(relative);
        }
    }
}
