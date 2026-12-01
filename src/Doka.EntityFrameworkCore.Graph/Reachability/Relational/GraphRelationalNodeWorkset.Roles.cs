namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphRelationalNodeWorkset<TNodeKey>
{
    private IEnumerable<string> TemporaryFields()
    {
        return _metadata
            .GetProperties()
            .Select(property =>
            {
                _facts.TryGetValue(property.Name, out var native);

                return $$"""
                    {{Quote(property.Name)}} {{
                        native?.ColumnType
                        ?? property.GetRelationalTypeMapping()
                            .StoreType
                    }}{{(native is null ? "" : _dialect.CollationSql(native, _sql))}}{{
                        true switch
                        {
                            _ when property.Name == "Sequence" => " NOT NULL PRIMARY KEY",
                            _ when property.IsNullable => " NULL",
                            _ => " NOT NULL",
                        }
                    }}
                    """;
            });
    }

    private string TemporaryAddress(
        string name
    )
    {
        return Quote(
            _dialect.TemporaryName(
                "dg_pair_"
                + name.ToLowerInvariant()
                + "_"
                + Guid
                    .NewGuid()
                    .ToString("N")));
    }

    /// <summary>Returns the native facts of the operation, graph and key lookup columns.</summary>
    private GraphNativeValueFacts[] LookupFacts(
        out string[] lookup
    )
    {
        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        lookup = GraphColumns()
            .Prepend("OperationId")
            .Concat(KeyColumns())
            .ToArray();

        return lookup
            .Select(column => _facts.TryGetValue(column, out var native)
                ? native
                : GraphRelationalResultLookupLayout.Value(
                    _metadata.FindProperty(column)!.GetRelationalTypeMapping(),
                    null,
                    _metadata.FindProperty(column)!.GetMaxLength()))
            .ToArray();
    }

    /// <summary>Plans the pair lookup as an inline table declaration or a later native statement, if indexable.</summary>
    private (string[] Inline, (string Index, string Columns)? Separate) PlanLookupIndex()
    {
        var facts = LookupFacts(out var lookup);

        if (!_dialect.CanIndexLookup(facts, _session))
        {
            return ([], null);
        }

        var index = Quote(
            "dg_pair_lk_"
            + Guid
                .NewGuid()
                .ToString("N"));

        var columns = Join(lookup);

        return _dialect.InlineLookupIndexSql(index, columns) is { } declaration
            ? ([declaration], null)
            : ([], (index, columns));
    }

    private async ValueTask<Role> CreateRoleAsync(
        string name,
        CancellationToken cancellationToken
    )
    {
        var descriptor = _binding.Descriptor.Workset;

        if (Installed)
        {
            var entity = descriptor.Model.FindEntityType(descriptor.Prefix + ":" + name)!;

            foreach (var property in entity.GetProperties())
            {
                if (Coordinate(property.Name) is { } coordinate)
                {
                    await _session
                        .QualifyWorkspaceCoordinateAsync(
                            _binding.Descriptor,
                            coordinate,
                            cancellationToken,
                            property)
                        .ConfigureAwait(false);
                }
            }

            var installed = new Role(_sql.DelimitIdentifier(entity.GetTableName()!, entity.GetSchema()));
            _roles.Add(installed);

            return installed;
        }

        var address = TemporaryAddress(name);
        var role = new Role(address);
        var (inline, separate) = PlanLookupIndex();
        _uncertainTemporary = true;
        await ExecuteAsync(
                _dialect.CreateTemporaryTableSql(
                    address,
                    string.Join(
                        ", ",
                        TemporaryFields()
                            .Concat(inline))),
                [],
                _ =>
                {
                    role.Creation = GraphRelationalTemporaryCreation.Capture(_session);
                    _roles.Add(role);
                    _uncertainTemporary = false;
                },
                cancellationToken)
            .ConfigureAwait(false);

        if (separate is var (index, columns))
        {
            await ExecuteAsync(
                    _dialect.CreateLookupIndexSql(address, index, columns),
                    [],
                    null,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        return role;
    }

    private GraphKeyComponentDescriptor? Coordinate(
        string name
    )
    {
        if (name.Length < 2
            || !int.TryParse(name.AsSpan(1), out var index))
        {
            return null;
        }

        return name[0] switch
        {
            'G' => _graph!.Components[index],
            'K' => _key.Components[index],
            _ => null,
        };
    }

    private sealed class Role
    {
        internal long Count;
        internal GraphRelationalTemporaryCreation Creation;

        public Role(
            string address
        )
        {
            Address = address;
        }

        internal string Address { get; }
    }
}
