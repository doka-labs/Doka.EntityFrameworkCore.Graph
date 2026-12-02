namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphCheckGrammar
{
    /// <summary>Owns one declared CHECK inventory and consumes each native predicate at most once.</summary>
    /// <remarks>Prepared syntax is confined to the current native metadata observation and its SQL modes.</remarks>
    internal sealed class Inventory : IDisposable
    {
        private readonly bool _ansiQuotes;
        private readonly CancellationToken _cancellationToken;
        private readonly IReadOnlyDictionary<string, IProperty> _columns;
        private readonly GraphExecutionScope _execution;
        private readonly CheckLexical.Prepared[] _expected;
        private readonly bool[] _matched;
        private readonly bool _noBackslashEscapes;
        private bool _disposed;
        private int _matchedCount;

        /// <summary>Compiles each declaration once and owns every reservation until disposal.</summary>
        internal Inventory(
            IReadOnlyList<string> expected,
            bool noBackslashEscapes,
            bool ansiQuotes,
            IReadOnlyDictionary<string, IProperty> columns,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            _expected = new CheckLexical.Prepared[expected.Count];
            _matched = new bool[expected.Count];
            _columns = columns;
            _execution = execution;
            _cancellationToken = cancellationToken;
            _noBackslashEscapes = noBackslashEscapes;
            _ansiQuotes = ansiQuotes;

            try
            {
                for (var index = 0; index < expected.Count; index++)
                {
                    _expected[index] = new CheckLexical.Prepared(
                        expected[index],
                        false,
                        noBackslashEscapes,
                        ansiQuotes,
                        execution,
                        cancellationToken);
                }
            }
            catch
            {
                Dispose();

                throw;
            }
        }

        /// <summary>Gets whether every declaration has a distinct accepted catalog predicate.</summary>
        internal bool Complete => _matchedCount == _expected.Length;

        /// <summary>Releases prepared declaration reservations, including partially constructed inventories.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            foreach (var expected in _expected)
            {
                // WHY: Constructor failure leaves unprepared array slots null before Dispose releases the inventory.
                // ReSharper disable once ConditionalAccessQualifierIsNonNullableAccordingToAPIContract
                expected?.Dispose();
            }
        }

        /// <summary>Parses one catalog expression and matches a still-unconsumed declaration.</summary>
        internal bool Observe(
            string sql
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _execution.Checkpoint(_cancellationToken);
            using var actual = new CheckLexical.Prepared(
                sql,
                true,
                _noBackslashEscapes,
                _ansiQuotes,
                _execution,
                _cancellationToken);

            // WHY: Exact matches across the complete inventory precede algebraic fallback, so a
            // rewritten predicate cannot consume a declaration that a later exact match requires.
            for (var index = 0; index < _expected.Length; index++)
            {
                if (!_matched[index]
                    && _expected[index]
                        .Matches(actual, _columns))
                {
                    _matched[index] = true;
                    _matchedCount++;

                    return true;
                }
            }

            if (actual.TryNormalize(out var normalized))
            {
                for (var index = 0; index < _expected.Length; index++)
                {
                    if (!_matched[index]
                        && _expected[index]
                            .TryNormalize(out var expected)
                        && StringComparer.Ordinal.Equals(expected, normalized))
                    {
                        _matched[index] = true;
                        _matchedCount++;

                        return true;
                    }
                }
            }

            return false;
        }
    }
}
