namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphNativeProtectionRead
{
    private static MySqlGraphNativeProtectionRead BeginRead(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        CancellationToken cancellationToken
    )
    {
        var read = new MySqlGraphNativeProtectionRead(scope, table);
        scope.BeginProtectionRead(read, cancellationToken);

        return read;
    }

    private async ValueTask<MySqlGraphNativeProtectionRead> DispatchAsync(
        string sql,
        IReadOnlyList<MySqlGraphParameter> parameters,
        CancellationToken cancellationToken,
        bool sorted = false
    )
    {
        RequirePendingTable(_scope, _table);
        var facts = await _scope
            .GetRuntimeFactsAsync(cancellationToken)
            .ConfigureAwait(false);

        await facts
            .EnsureTransactionalAsync(_scope.Lease, _scope.Execution, [_table.Metadata], cancellationToken)
            .ConfigureAwait(false);

        // WHY: A page or point batch is matched by its native key order, which a secondary access path has to sort.
        var statement = sorted
            ? MySqlGraphExactSort.Apply(sql, facts.IsMariaDb)
            : sql;

        await MySqlGraphCommand
            .ReadProtectionAsync(_scope.Lease, _scope.Execution, statement, parameters, this, cancellationToken)
            .ConfigureAwait(false);

        return this;
    }

    /// <summary>Retains the actual EF cleanup owner before successful input capture can fail.</summary>
    internal void AttachNativeReader(
        RelationalDataReader reader,
        MySqlDataReader? nativeReader
    )
    {
        _reader = reader;
        _nativeReader = nativeReader;
    }

    private void PrepareNativePrefix(
        IReadOnlyDictionary<IProperty, object?> values,
        IReadOnlyDictionary<IProperty, object?>? alternative,
        List<MySqlGraphParameter> parameters
    )
    {
        var position = 0;
        _prefixBindings = PreparePrefixBindings(values, parameters, ref position);
        _alternativePrefixBindings = alternative is null
            ? null
            : PreparePrefixBindings(alternative, parameters, ref position);

        if (position != parameters.Count)
        {
            throw Invariant("The actual native prefix does not own every generated guard input.");
        }
    }

    private Dictionary<IProperty, string?> PreparePrefixBindings(
        IReadOnlyDictionary<IProperty, object?> values,
        List<MySqlGraphParameter> parameters,
        ref int position
    )
    {
        var bindings = new Dictionary<IProperty, string?>(values.Count);

        foreach (var (property, value) in values)
        {
            if (!_table.Properties.Contains(property))
            {
                throw Invariant("The native prefix requires its actual mapped scalar properties.");
            }

            if (value is null)
            {
                bindings.Add(property, null);

                continue;
            }

            if (position >= parameters.Count
                || parameters[position].Name != "guard" + position.ToString(CultureInfo.InvariantCulture)
                || !ReferenceEquals(parameters[position].Mapping, property.GetRelationalTypeMapping()))
            {
                throw Invariant("The native prefix differs from its actual generated mapped input slot.");
            }

            bindings.Add(property, parameters[position++].Name);
        }

        return bindings;
    }

    /// <summary>Copies only declared prefix inputs after the same dispatch proves genuine native execution.</summary>
    internal void CaptureNativePrefix(
        MySqlGraphCommandExecutionObservation.Producer producer,
        DbCommand command,
        DbDataReader reader
    )
    {
        if (_prefixBindings is not null)
        {
            _nativePrefix = Prefix.Capture(this, producer, command, reader);
            _prefixBindings = null;
            _alternativePrefixBindings = null;
        }
    }

    /// <summary>Returns the actual completed range's once-converted native prefix.</summary>
    internal Prefix RequireNativePrefix(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table
    )
    {
        var prefix = _nativePrefix ?? throw Invariant("The native range has no successful sealed prefix inputs.");
        prefix.RequireCurrent(scope, table);

        return prefix;
    }
}
