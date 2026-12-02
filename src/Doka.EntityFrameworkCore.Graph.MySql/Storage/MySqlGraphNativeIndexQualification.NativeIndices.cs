namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphNativeIndexQualification
{
    private sealed class NativeIndices
    {
        private readonly List<NativeGuardIndex> _candidates;
        private readonly IndexState[] _states;
        private readonly MySqlGraphMutationTable _table;
        private bool _additionalUnique;
        private int _currentCandidate = -1;
        private string? _currentName;
        private bool _currentValid;
        private int _position;

        private NativeIndices(
            MySqlGraphMutationTable table
        )
        {
            _table = table;
            _candidates = GuardIndices(table);
            _states = new IndexState[_candidates.Count];
        }

        internal IReadOnlyList<NativeGuardIndex> Candidates => _candidates;

        internal static async Task InspectAsync(
            MySqlGraphMutationScope scope,
            MySqlGraphMutationTable table,
            Action<NativeIndices> inspect,
            CancellationToken cancellationToken
        )
        {
            // WHY: Catalog size must not consume one search-state record per index column.
            // Reserve one owner before allocating the fixed model summary; retain no native row list.
            scope.Execution.Retain(1);
            Exception? failure = null;

            try
            {
                var actual = new NativeIndices(table);
                await MySqlGraphNativeIndexFacts
                    .ReadAsync(
                        scope,
                        table.Metadata,
                        actual.Add,
                        () =>
                        {
                            actual.FinishCurrent();

                            // WHY: A native rejection must precede original EF owner disposal so an
                            // independent cleanup fault cannot replace the actual schema/header failure.
                            inspect(actual);
                        },
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            GraphReadCleanup.Throw(MySqlGraphMutationCleanup.Release(scope.Boundary, scope.Execution, 1, failure));
        }

        private void Add(
            MySqlGraphNativeIndexFacts.Row row
        )
        {
            if (_currentName != row.Name)
            {
                FinishCurrent();
                _currentName = row.Name;
                _currentCandidate = Find(row.Name);
                _position = 0;
                _currentValid = true;
            }

            // WHY: An undeclared unique constraint remains relevant even though it cannot
            // become a declared access path. Unknown catalog rows are consumed, never omitted.
            _additionalUnique |= row.Unique && row.Name != "PRIMARY";

            if (_currentCandidate < 0)
            {
                return;
            }

            var candidate = _candidates[_currentCandidate];
            _currentValid &= _position < candidate.Properties.Count
                && row.Position == _position + 1
                && row is { Prefix: null, Type: "BTREE", Ignored: "NO" }
                && row.Unique == candidate.Unique
                && row.Column
                == candidate
                    .Properties[_position]
                    .GetColumnName(_table.Store);

            _position++;
        }

        private void FinishCurrent()
        {
            if (_currentCandidate < 0)
            {
                return;
            }

            var matches = _currentValid && _position == _candidates[_currentCandidate].Properties.Count;
            _states[_currentCandidate] = _states[_currentCandidate] is not IndexState.Absent || !matches
                ? IndexState.Invalid
                : IndexState.Match;
        }

        private int Find(
            string name
        )
        {
            for (var index = 0; index < _candidates.Count; index++)
            {
                if (_candidates[index].Name == name)
                {
                    return index;
                }
            }

            return -1;
        }

        internal bool Contains(
            string name
        )
        {
            var index = Find(name);

            return index >= 0 && _states[index] is not IndexState.Absent;
        }

        internal bool Matches(
            MySqlGraphMutationTable table,
            NativeGuardIndex candidate
        )
        {
            var index = Find(candidate.Name);

            if (!ReferenceEquals(_table.Metadata, table.Metadata)
                || index < 0
                || _states[index] is not IndexState.Match)
            {
                return false;
            }

            var expected = _candidates[index];

            if (expected.Unique != candidate.Unique
                || expected.Properties.Count != candidate.Properties.Count)
            {
                return false;
            }

            // WHY: Matches keeps the existing first-match or first-failure exit while walking expected.Properties.
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var property = 0; property < expected.Properties.Count; property++)
            {
                if (!ReferenceEquals(expected.Properties[property], candidate.Properties[property]))
                {
                    return false;
                }
            }

            return true;
        }

        internal bool HasAdditionalUnique() => _additionalUnique;

        private enum IndexState : byte { Absent, Invalid, Match }
    }
}
