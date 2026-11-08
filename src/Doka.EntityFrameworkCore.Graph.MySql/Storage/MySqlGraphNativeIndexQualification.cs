namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Qualifies declared native access paths against frame-owned raw catalog observations.</summary>
internal static class MySqlGraphNativeIndexQualification
{
    /// <summary>Selects a complete actual PK access path while retaining every native read predicate.</summary>
    internal static IReadOnlyList<IProperty> GuardPrefix(
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> selected,
        IReadOnlyList<IProperty>? alternative = null
    )
    {
        if (selected.Any(property => !table.Properties.Contains(property))
            || alternative?.Any(property => !table.Properties.Contains(property)) is true)
        {
            throw Unsupported("A native access guard requires only this actual table's mapped properties.");
        }

        if (table.Metadata.FindPrimaryKey() is not { } primary)
        {
            return selected;
        }

        // WHY: Require each primary-key column in both selected prefixes before using the complete native guard prefix.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var index = 0; index < primary.Properties.Count; index++)
        {
            var property = primary.Properties[index];

            if (!selected.Contains(property)
                || (alternative is not null && !alternative.Contains(property)))
            {
                return selected;
            }
        }

        return primary.Properties;
    }

    /// <summary>Qualifies an actual table/index tuple through the existing frame's native catalog authority.</summary>
    internal static async ValueTask<string> QualifyIndexAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> prefix,
        CancellationToken cancellationToken
    )
    {
        using var observation = scope.BeginNativeScalarObservation(cancellationToken);

        return await QualifyIndexCoreAsync(scope, table, GuardPrefix(table, prefix), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Reuses the index authority under the exact scalar observation already held by the caller.</summary>
    internal static ValueTask<string> QualifyIndexForScalarAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> prefix,
        MySqlGraphMutationScope.NativeObservation actualObservation,
        CancellationToken cancellationToken
    )
    {
        actualObservation.RequireScalarCurrent(scope, cancellationToken);

        return QualifyIndexCoreAsync(scope, table, GuardPrefix(table, prefix), cancellationToken);
    }

    /// <summary>Prepares the guard under the exact native producer that already owns pending observation.</summary>
    internal static ValueTask<string> QualifyIndexAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> prefix,
        MySqlGraphNativeProtectionRead actualRead,
        CancellationToken cancellationToken
    )
    {
        actualRead.RequirePendingTable(scope, table);

        return QualifyIndexCoreAsync(scope, table, prefix, cancellationToken);
    }

    private static async ValueTask<string> QualifyIndexCoreAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> prefix,
        CancellationToken cancellationToken
    )
    {
        var facts = await scope
            .GetRuntimeFactsAsync(cancellationToken)
            .ConfigureAwait(false);

        await facts
            .EnsureTransactionalAsync(scope.Lease, scope.Execution, [table.Metadata], cancellationToken)
            .ConfigureAwait(false);

        string? selected = null;
        await NativeIndices
            .InspectAsync(
                scope,
                table,
                actual =>
                {
                    var candidates = actual.Candidates;

                    // WHY: The raw stream summarizes every installed index, including unknown unique
                    // constraints. Only the existing declared candidates can qualify an access path.
                    // ReSharper disable once ForCanBeConvertedToForeach
                    for (var index = 0; index < candidates.Count; index++)
                    {
                        var candidate = candidates[index];

                        if (!Prefix(candidate.Properties, prefix))
                        {
                            continue;
                        }

                        if (actual.Matches(table, candidate))
                        {
                            selected = candidate.Name;

                            break;
                        }

                        if (actual.Contains(candidate.Name))
                        {
                            throw Unsupported(
                                "The actual native guard differs from its complete declared index tuple.");
                        }
                    }

                    if (selected is null)
                    {
                        throw Unsupported("The complete physical guard has no qualified native left-prefix index.");
                    }
                },
                cancellationToken)
            .ConfigureAwait(false);

        scope.Validate(cancellationToken);

        return selected ?? throw Unsupported("The complete physical guard has no qualified native left-prefix index.");
    }

    /// <summary>Consumes one raw post-MDL inventory under the actual closed, still-pending table read.</summary>
    internal static async ValueTask RequireLocatorIndicesAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> prefix,
        string index,
        MySqlGraphNativeProtectionRead actualRead,
        CancellationToken cancellationToken
    )
    {
        actualRead.RequireClosedTable(scope, table);
        var primary = table.Metadata.FindPrimaryKey()
            ?? throw Unsupported("A native physical locator requires its complete actual primary-key declaration.");

        await NativeIndices
            .InspectAsync(
                scope,
                table,
                actual =>
                {
                    var candidate = actual.Candidates.SingleOrDefault(candidate => candidate.Name == index);

                    if (candidate is null
                        || !Prefix(candidate.Properties, prefix))
                    {
                        throw Unsupported("The forced guard is not the actual declared complete left-prefix index.");
                    }

                    if (!actual.Matches(table, candidate)
                        || !actual.Matches(table, new NativeGuardIndex("PRIMARY", primary.Properties, true)))
                    {
                        throw Unsupported(
                            "The held table has no complete unique native PRIMARY and matching forced guard.");
                    }
                },
                cancellationToken)
            .ConfigureAwait(false);

        actualRead.RequireClosedTable(scope, table);
    }

    private static bool Prefix(
        IReadOnlyList<IProperty> properties,
        IReadOnlyList<IProperty> prefix
    ) => properties.Count >= prefix.Count
        && properties
            .Take(prefix.Count)
            .All(prefix.Contains);

    private static List<NativeGuardIndex> GuardIndices(
        MySqlGraphMutationTable table
    )
    {
        var candidates = new List<NativeGuardIndex>();

        if (table.Metadata.FindPrimaryKey() is { } primary)
        {
            candidates.Add(new NativeGuardIndex("PRIMARY", primary.Properties, true));
        }

        foreach (var key in table.Metadata.GetKeys())
        {
            if (!key.IsPrimaryKey()
                && key.GetName() is { } name)
            {
                candidates.Add(new NativeGuardIndex(name, key.Properties, true));
            }
        }

        foreach (var index in table.Metadata.GetIndexes())
        {
            if (index.GetDatabaseName() is { } name)
            {
                candidates.Add(new NativeGuardIndex(name, index.Properties, index.IsUnique));
            }
        }

        return candidates;
    }

    /// <summary>Requires the header's complete unique primary identity and rejects additional unique
    /// constraints.</summary>
    internal static async ValueTask EnsureHeaderUniqueAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        CancellationToken cancellationToken
    )
    {
        using var observation = scope.BeginNativeScalarObservation(cancellationToken);
        var primary = table.Metadata.FindPrimaryKey()
            ?? throw Unsupported("The adjacency header has no complete declared primary identity.");

        await NativeIndices
            .InspectAsync(
                scope,
                table,
                actual =>
                {
                    if (actual.HasAdditionalUnique())
                    {
                        throw Invariant("The actual adjacency header has an additional unique constraint.");
                    }

                    if (!actual.Matches(table, new NativeGuardIndex("PRIMARY", primary.Properties, true)))
                    {
                        throw Unsupported("The actual adjacency header lost its complete unique primary identity.");
                    }
                },
                cancellationToken)
            .ConfigureAwait(false);

        scope.Validate(cancellationToken);
    }

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    private static GraphQueryException Unsupported(
        string message
    ) => new(GraphQueryFailureReason.UnsupportedCombination, message);

    private sealed record NativeGuardIndex(
        string Name,
        IReadOnlyList<IProperty> Properties,
        bool Unique
    );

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

        internal static async ValueTask InspectAsync(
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
