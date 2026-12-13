namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalSetTable
{
    private string? _borrowedPairs;

    /// <summary>Installed result roles retain their explicit owner and physical layout.</summary>
    internal bool CanBorrowPairs => !Installed;

    /// <summary>Limits the statement-local fence to borrowed projections on the requesting dialect.</summary>
    internal bool MaterializePairs => _borrowedPairs is not null && _dialect.MaterializeBorrowedPairs;

    /// <summary>Keeps the edge before its two principal lookups on SQLite.</summary>
    internal string BorrowedPairJoin => _dialect.MaterializeBorrowedPairs ? "CROSS JOIN" : "JOIN";

    /// <inheritdoc />
    internal override string SnapshotJoin(
        string address,
        bool reverse = false
    ) => address == nameof(BorrowPairs) ? BorrowedPairJoin : base.SnapshotJoin(address, reverse);

    /// <inheritdoc />
    internal override async ValueTask<string> CreateLookupAsync(
        IReadOnlyList<IReadOnlyList<string>> tuples,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var eligible = new bool[tuples.Count];

        for (var index = 0; index < tuples.Count; index++)
        {
            var tuple = tuples[index];
            List<GraphNativeValueFacts> facts = [];

            // WHY: Qualify each indexed tuple column in order before the native index budget is evaluated.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var columnIndex = 0; columnIndex < tuple.Count; columnIndex++)
            {
                var column = tuple[columnIndex];
                var property = Metadata.FindProperty(column)
                    ?? throw new InvalidOperationException("A result lookup requires its complete existing tuple.");

                var native = !Installed && Coordinate(column) is { } component
                    ? await _session
                        .QualifyWorkspaceCoordinateAsync(
                            _binding.Descriptor,
                            component,
                            cancellationToken,
                            property)
                        .ConfigureAwait(false)
                    : GraphRelationalResultLookupLayout.Value(
                        property.GetRelationalTypeMapping(),
                        null,
                        property.GetMaxLength());

                facts.Add(native with { MaxLength = native.MaxLength ?? property.GetMaxLength() });
            }

            eligible[index] = _dialect.CanIndexLookup(facts, _session);
        }

        var (inline, separate) = PlanLookupIndexes(tuples, eligible);

        var address = await CreateCoreAsync(inline, cancellationToken)
            .ConfigureAwait(false);

        MarkUnindexed(address, tuples, eligible);

        foreach (var (name, columns) in separate)
        {
            await ExecuteAsync(
                    _dialect.CreateLookupIndexSql(address, name, columns),
                    [],
                    null,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        return address;
    }

    /// <summary>Splits covering temporary lookups into inline table declarations and later native statements.</summary>
    private (List<string> Inline, List<(string Name, string Columns)> Separate) PlanLookupIndexes(
        IReadOnlyList<IReadOnlyList<string>> tuples,
        bool[] eligible
    )
    {
        List<string> inline = [];
        List<(string Name, string Columns)> separate = [];

        if (Installed)
        {
            return (inline, separate);
        }

        foreach (var index in GraphResultLookupLayout.Covers(tuples, eligible))
        {
            var name = Quote(
                "dg_lk_"
                + Guid
                    .NewGuid()
                    .ToString("N"));

            var columns = string.Join(
                ", ",
                tuples[index]
                    .Select(Quote));

            if (_dialect.InlineLookupIndexSql(name, columns) is { } declaration)
            {
                inline.Add(declaration);
            }
            else
            {
                separate.Add((name, columns));
            }
        }

        return (inline, separate);
    }

    /// <summary>Marks ineligible tuples in the role SQL to preserve their native domain.</summary>
    private void MarkUnindexed(
        string address,
        IReadOnlyList<IReadOnlyList<string>> tuples,
        bool[] eligible
    )
    {
        for (var index = 0; index < tuples.Count; index++)
        {
            if (!eligible[index])
            {
                // WHY: Optional access paths never truncate or reject a complete native equality domain.
                Require(address)
                    .UnindexedLookups
                    .Add(
                        $$""" /* unindexed reference lookup: {{string.Join(",", tuples[index])}} */""");
            }
        }
    }

    private IEntityType InstalledRole()
    {
        if (_roles.Count >= GraphWorksetDescriptor.ResultRoles.Count)
        {
            throw new InvalidOperationException("The finite result-role inventory is exhausted.");
        }

        var entity = _binding.Descriptor.Workset.Model.FindEntityType(
            _binding.Descriptor.Workset.ResultStorageEntityName(GraphWorksetDescriptor.ResultRoles[_roles.Count]))!;

        GraphRelationalResultLookupLayout.Require(entity, _binding.Descriptor, _roles.Count, _dialect);

        return entity;
    }

    private string FieldSql(
        IProperty property,
        GraphNativeValueFacts? native
    )
    {
        var field = $$"""
            {{Quote(property.Name)}} {{
                native?.ColumnType
                ?? property.GetRelationalTypeMapping()
                    .StoreType
            }}
            """;

        if (native is not null)
        {
            field += _dialect.CollationSql(native, _sql);
        }

        return field
            + true switch
            {
                _ when property.Name == "Sequence" => " NOT NULL PRIMARY KEY",
                _ when property.IsNullable => " NULL",
                _ => " NOT NULL",
            };
    }

    /// <summary>Binds a private step projection without assuming ownership of a second native copy.</summary>
    internal string BorrowPairs(
        string projection
    )
    {
        _borrowedPairs = projection;

        return nameof(BorrowPairs);
    }

    internal override string RelationSql(
        string address
    )
    {
        if (address == nameof(BorrowPairs)
            && _borrowedPairs is not null)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            return _borrowedPairs;
        }

        var role = Require(address);

        return $$"""
            SELECT {{string.Join(", ", Metadata.GetProperties().Select(property => Quote(property.Name)))}}
            FROM {{address}}
            WHERE {{ScopePredicate()}}{{string.Concat(role.UnindexedLookups)}}
            """;
    }

    internal override IQueryable<Dictionary<string, object>> Root(
        string address
    ) => RootSql(RelationSql(address));

    internal override string Match(
        string left,
        string right
    ) => _dialect.MatchResult(left, right);

    internal override IQueryable<Dictionary<string, object>> RootSql(
        string sql,
        GraphRelationalSetStorage? additional = null
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var scoped = ScopeParameters();

        // WHY: Initial and final relations have independent parameter prefixes and installed ownership IDs.
        if (additional is not null
            && !ReferenceEquals(additional, this))
        {
            var other = (GraphRelationalSetTable)additional;
            ObjectDisposedException.ThrowIf(other._disposed, other);
            scoped.AddRange(other.ScopeParameters());
        }

        _session.Validate(_execution, CancellationToken.None);
        using var command = _session
            .Context
            .Database
            .GetDbConnection()
            .CreateCommand();

        var parameters = scoped
            .Select(parameter => parameter.Create(command))
            .Cast<object>()
            .ToArray();

        var query = _session
            .Context
            .Set<Dictionary<string, object>>(Metadata.Name)
            .FromSqlRaw(GraphRelationalSourceQuery.SqlRootLiteral(sql), parameters)
            .AsNoTracking();

        if (_published)
        {
            new RootReceipts(_knownRoots).Visit(query.Expression);
        }

        return query;
    }
}
