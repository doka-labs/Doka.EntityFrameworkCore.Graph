namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphSetTable
{
    private void RequireLookupTuples(
        IReadOnlyList<IReadOnlyList<string>> tuples
    )
    {
        if (tuples.Any(tuple => tuple.Count == 0
            || tuple
                .Distinct(StringComparer.Ordinal)
                .Count()
            != tuple.Count
            || tuple.Any(column => Metadata.FindProperty(column) is null)))
        {
            throw new InvalidOperationException("A result lookup requires complete distinct declared coordinates.");
        }
    }

    /// <summary>Declares every result column with its native collation or character set and nullability.</summary>
    private List<string> LookupFields(
        IReadOnlyList<string>? pairs = null,
        bool clustered = false
    )
    {
        List<string> fields = [];

        foreach (var property in Metadata.GetProperties())
        {
            if (pairs is not null
                && !pairs.Contains(property.Name))
            {
                continue;
            }

            var identifierSql = Quote(property.Name);
            var storeTypeSql = property.GetRelationalTypeMapping()
                .StoreType;

            var sql = $$"""
                {{identifierSql}} {{storeTypeSql}}
                """;

            if (property.Name.Length > 1
                && int.TryParse(property.Name.AsSpan(1), out var index))
            {
                var key = true switch
                {
                    _ when property.Name[0] == 'G' => _graphKey!,
                    _ when property.Name[0] == 'E' => Session.Descriptor.Sources
                        .First(source => source.Kind is GraphSourceKind.Edge)
                        .Key!,
                    _ => MySqlGraphWorksetModelPolicy.NodeKey(Session.Descriptor),
                };

                var native = MySqlGraphWorksetModelPolicy.Native(key.Components[index]);

                if (native.Collation is { } collation)
                {
                    sql += $$""" COLLATE {{Quote(collation)}}""";
                }
                else if (native.CharacterSet is { } charset)
                {
                    sql += $$""" CHARACTER SET {{Quote(charset.Value)}}""";
                }
            }

            sql += true switch
            {
                _ when property.Name == "Sequence" => " NOT NULL PRIMARY KEY",
                _ when clustered => " NOT NULL",

                // WHY: A missing principal must survive the outer join until the admission check.
                _ when pairs is not null || property.IsNullable => " NULL",
                _ => " NOT NULL",
            };

            fields.Add(sql);
        }

        return fields;
    }

    private void AddCoverKeys(
        List<string> fields,
        IReadOnlyList<IReadOnlyList<string>> tuples,
        bool[] eligible
    )
    {
        var covers = GraphResultLookupLayout.Covers(tuples, eligible);

        // WHY: Append each qualified covering tuple's KEY declaration using its original stable purpose position.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var coverIndex = 0; coverIndex < covers.Count; coverIndex++)
        {
            var index = covers[coverIndex];

            fields.Add(
                $$"""
                KEY {{Quote(GraphResultLookupLayout.Name(index))}} ({{
                    string.Join(
                        ", ",
                        tuples[index]
                            .Select(Quote))
                }})
                """);
        }
    }

    /// <inheritdoc />
    internal override async ValueTask<string> CreateLookupAsync(
        IReadOnlyList<IReadOnlyList<string>> tuples,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _context.Validate(cancellationToken);

        RequireLookupTuples(tuples);

        string address;

        if (_installed)
        {
            await ClaimInstalledAsync(cancellationToken)
                .ConfigureAwait(false);

            if (_roles.Count >= GraphWorksetDescriptor.ResultRoles.Count)
            {
                throw new InvalidOperationException("The finite installed result role inventory is exhausted.");
            }

            var name = Session.Descriptor.Workset.ResultStorageEntityName(
                GraphWorksetDescriptor.ResultRoles[_roles.Count]);

            address = Address(Session.Descriptor.Workset.Model.FindEntityType(name)!);
        }
        else
        {
            var fields = LookupFields();
            List<string> reference = [];
            var eligible = new bool[tuples.Count];

            for (var index = 0; index < tuples.Count; index++)
            {
                var tuple = tuples[index];
                eligible[index] = await MySqlGraphWorksetModelPolicy
                    .QualifyResultLookupAsync(
                        Session,
                        Metadata,
                        tuple,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (!eligible[index])
                {
                    reference.Add($$""" /* unindexed reference lookup: {{string.Join(",", tuple)}} */""");
                }
            }

            AddCoverKeys(fields, tuples, eligible);

            var table = await _workspace
                .CreateRoleAsync(
                    NextRole(),
                    $$"""{{string.Join(", ", fields)}}{{string.Concat(reference)}}""",
                    cancellationToken)
                .ConfigureAwait(false);

            address = table.Address;
        }

        _roles.Add(address, new Role());

        return address;
    }

    private string NextRole() => _producerRole + "_" + _roles.Count.ToString(CultureInfo.InvariantCulture);

    /// <summary>Describes a temporary root whose creation is required before its first native read.</summary>
    internal IQueryable<Dictionary<string, object>> PendingRoot()
    {
        if (_installed || _roles.Count != 0)
        {
            throw new InvalidOperationException("A deferred result needs an unused temporary workspace.");
        }

        return RootSql(ScopedSql(MySqlGraphTemporaryWorkspace.RoleAddress(_context, NextRole())));
    }

    internal override string RelationSql(
        string table
    )
    {
        var role = RequireRole(table);

        if (role.CurrentPairs is { } current)
        {
            return current;
        }

        if (role.PairProjection is { } columns)
        {
            // WHY: This temporary table belongs exclusively to this graph and snapshot. Its
            // source projection already applied the native scope and canonical principal joins.
            return $"SELECT {columns} FROM {table}";
        }

        return ScopedSql(table);
    }

    private string ScopedSql(
        string table
    ) => $$"""
        SELECT {{
            string.Join(
                ", ",
                Metadata
                    .GetProperties()
                    .Select(property => Quote(property.Name)))
        }} FROM {{table}} WHERE {{ScopePredicate()}}
        """;

    internal override IQueryable<Dictionary<string, object>> Root(
        string table
    ) => RootSql(RelationSql(table));

    /// <summary>Borrows native scope values only for an actual live role of this result owner.</summary>
    internal IReadOnlyList<MySqlGraphParameter> ReadParameters(
        string table,
        CancellationToken cancellationToken
    )
    {
        _ = RequireRole(table);
        _context.Validate(cancellationToken);

        return ScopeParameters()
            .AsReadOnly();
    }

    internal override string Match(
        string left,
        string right
    ) => $$"""{{left}} <=> {{right}}""";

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
            var other = (MySqlGraphSetTable)additional;
            ObjectDisposedException.ThrowIf(other._disposed, other);
            scoped.AddRange(other.ScopeParameters());
        }

        var query = Session
            .Context
            .Set<Dictionary<string, object>>(Metadata.Name)
            .FromSqlRaw(
                GraphRelationalSourceQuery.SqlRootLiteral(sql),
                MySqlGraphSourceQuery.NativeParameters(Session, scoped))
            .AsNoTracking();

        if (_published)
        {
            new RootReceipts(_knownRoots).Visit(query.Expression);
        }

        return query;
    }
}
