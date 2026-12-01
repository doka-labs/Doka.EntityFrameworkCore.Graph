namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphWriteProtection
{
    private async ValueTask<bool> SamePhysicalAsync(
        ProtectedRow first,
        ProtectedRow second,
        CancellationToken cancellationToken
    )
    {
        var correspondence = MySqlGraphPhysicalIdentity.Correspondence(first.Source, second.Source);

        if (correspondence is null)
        {
            return false;
        }

        var table = SourceWitnesses.ModelTable(first.Source.Metadata);
        List<MySqlGraphParameter> parameters = [];
        var left = new Dictionary<IProperty, object?>();
        var right = new Dictionary<IProperty, object?>();

        // WHY: Ordinary and protected aliases now share the exact same complete native
        // primary-column correspondence. Current physical SQL and locks remain this reader's owner.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < correspondence.Count; index++)
        {
            var pair = correspondence[index];
            left.Add(pair.First, first.Value(pair.First));
            right.Add(pair.First, second.Value(pair.Second));
        }

        var sql = $$"""
            SELECT 1 FROM {{TableAddress(table)}} WHERE {{Match(table, left, parameters)}} AND
             {{Match(table, right, parameters)}} LOCK IN SHARE MODE
            """;

        var same = false;

        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            reader = await MySqlGraphCommand
                .ReadAsync(
                    Frame.Lease,
                    Frame.Execution,
                    sql,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            same = await reader
                .DbDataReader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(Frame.Boundary, reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);

        Frame.Validate(cancellationToken);

        return same;
    }

    /// <summary>Compares complete protected canonical nodes using actual current native column semantics.</summary>
    private async ValueTask<bool> SameNodeAsync(
        ProtectedRow first,
        ProtectedRow second,
        CancellationToken cancellationToken
    )
    {
        Validate();

        if (!_rows.Contains(first)
            || !_rows.Contains(second))
        {
            throw new InvalidOperationException("A node comparison requires this operation's actual protected rows.");
        }

        List<MySqlGraphParameter> parameters = [];
        var sql = SameNodeSql(first, second, parameters);

        var same = false;

        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            reader = await MySqlGraphCommand
                .ReadAsync(
                    Frame.Lease,
                    Frame.Execution,
                    sql,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            if (!await reader
                .DbDataReader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invariant("A protected canonical node lost its current native principal.");
            }

            same = reader.DbDataReader.GetBoolean(0);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(Frame.Boundary, reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);

        Frame.Validate(cancellationToken);

        return same;
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>
    /// Compares both protected canonical node tuples column by column under their current native rows.
    /// </summary>
    private string SameNodeSql(
        ProtectedRow first,
        ProtectedRow second,
        List<MySqlGraphParameter> parameters
    )
    {
        var left = SourceWitnesses.ModelTable(first.Source.Metadata);
        var right = SourceWitnesses.ModelTable(second.Source.Metadata);
        var firstKey = first.Source.Key!;
        var secondKey = second.Source.Key!;
        var predicates = new List<string>(firstKey.Components.Count);

        if (firstKey.Components.Count != secondKey.Components.Count)
        {
            throw Invariant("Protected canonical node tuples have different complete shapes.");
        }

        // WHY: SameNodeAsync appends firstKey.Components entries directly in their existing traversal order.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < firstKey.Components.Count; index++)
        {
            predicates.Add(
                $$"""
                ({{
                    SameNodeComponent(firstKey.Components[index], left, "first", parameters)
                }} <=> {{
                    SameNodeComponent(secondKey.Components[index], right, "second", parameters)
                }})
                """);
        }

        var firstLocator = left.Metadata.FindPrimaryKey()!.Properties.ToDictionary(
            property => property,
            first.Value);

        var secondLocator = right.Metadata.FindPrimaryKey()!.Properties.ToDictionary(
            property => property,
            second.Value);

        return $$"""
            SELECT {{string.Join(" AND ", predicates)}} FROM {{TableAddress(left)}} AS {{Quote("first")}} CROSS
             JOIN {{TableAddress(right)}} AS {{Quote("second")}} WHERE {{
                 Match(left, firstLocator, parameters, "first")
             }} AND {{
                 Match(right, secondLocator, parameters, "second")
             }} LOCK IN SHARE MODE
            """;
    }

    private string SameNodeComponent(
        GraphKeyComponentDescriptor component,
        MySqlGraphMutationTable table,
        string alias,
        List<MySqlGraphParameter> parameters
    )
    {
        if (component.Property is { } property)
        {
            return $$"""{{Quote(alias)}}.{{Column(table, property.Metadata)}}""";
        }

        var mappings = _binding.Context.GetService<IRelationalTypeMappingSource>();
        var mapping = MySqlGraphProjection.NativeMapping(component, mappings);
        var name = "canonical" + parameters.Count.ToString(CultureInfo.InvariantCulture);
        parameters.Add(new MySqlGraphParameter(name, mapping, component.Literal!.Value, false));

        return $$"""
            @{{name}}{{
                (component.NativeValue is { ProviderClrType: var provider, Collation: { } collation }
                    && provider == typeof(string)
                        ? $$""" COLLATE {{Quote(collation)}}"""
                        : string.Empty)
            }}
            """;
    }
}
