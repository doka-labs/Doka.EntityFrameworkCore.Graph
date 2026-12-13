namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Shares actual native literal equality without creating protection or a proof baseline.</summary>
internal static class MySqlGraphNativeLiteralEquality
{
    /// <summary>Splits one actual canonical operand through the existing declared key authority.</summary>
    internal static ValueTask<bool> MatchAsync(
        MySqlGraphMutationScope scope,
        GraphKeyDescriptor key,
        GraphKeyValue operand,
        CancellationToken cancellationToken
    ) => MatchAsync(scope, key, MySqlGraphProjection.Split(key, operand), cancellationToken);

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Compares every virtual coordinate using the existing mapped native literal semantics.</summary>
    internal static async ValueTask<bool> MatchAsync(
        MySqlGraphMutationScope scope,
        GraphKeyDescriptor key,
        IReadOnlyList<object?> components,
        CancellationToken cancellationToken
    )
    {
        if (components.Count != key.Components.Count)
        {
            throw Invariant("An endpoint family comparison omitted a complete canonical coordinate.");
        }

        scope.Validate(cancellationToken);
        var mappings = scope.Lease.Context.GetService<IRelationalTypeMappingSource>();
        List<MySqlGraphParameter> parameters = [];
        List<string> predicates = [];

        for (var index = 0; index < key.Components.Count; index++)
        {
            var component = key.Components[index];

            if (component.Literal is not { } literal)
            {
                continue;
            }

            var mapping = MySqlGraphProjection.NativeMapping(component, mappings);
            await PrepareCollationAsync(scope, mapping, component.NativeValue?.Collation, cancellationToken)
                .ConfigureAwait(false);

            predicates.Add(
                NativeEquality(
                    scope,
                    mapping,
                    component.NativeValue?.Collation,
                    components[index],
                    literal.Value,
                    parameters));
        }

        if (predicates.Count == 0)
        {
            return true;
        }

        return await ReadNativeEqualitiesAsync(scope, predicates, parameters, cancellationToken)
            .ConfigureAwait(false);
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Compares a mapped structural constant under its already qualified native collation.</summary>
    internal static async ValueTask<bool> MatchMappedAsync(
        MySqlGraphMutationScope scope,
        RelationalTypeMapping mapping,
        string? collation,
        object? left,
        object? right,
        CancellationToken cancellationToken
    )
    {
        scope.Validate(cancellationToken);
        await PrepareCollationAsync(scope, mapping, collation, cancellationToken)
            .ConfigureAwait(false);

        List<MySqlGraphParameter> parameters = [];
        var predicate = NativeEquality(scope, mapping, collation, left, right, parameters);

        return await ReadNativeEqualitiesAsync(scope, [predicate], parameters, cancellationToken)
            .ConfigureAwait(false);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Orders complete captured graph coordinates using the same qualified native parameter channel.</summary>
    internal static async ValueTask<int> CompareKeysAsync(
        MySqlGraphMutationScope scope,
        GraphKeyDescriptor key,
        IReadOnlyList<object?> left,
        IReadOnlyList<object?> right,
        CancellationToken cancellationToken
    )
    {
        if (left.Count != key.Components.Count
            || right.Count != key.Components.Count)
        {
            throw Invariant("Native graph ordering requires both complete canonical coordinate tuples.");
        }

        var cache = scope.GetNativeTableFactsCache();
        var comparison = new MySqlGraphNativeKeyComparison(key, left, right);

        if (cache.TryGetComparison(comparison, cancellationToken, out var known))
        {
            scope.Execution.AcquireTransition();

            return known;
        }

        var mappings = scope.Lease.Context.GetService<IRelationalTypeMappingSource>();
        List<MySqlGraphParameter> parameters = [];
        var equal = new string[key.Components.Count];
        var less = new string[key.Components.Count];
        List<string> representable = [];

        for (var index = 0; index < key.Components.Count; index++)
        {
            var component = key.Components[index];
            var mapping = MySqlGraphProjection.NativeMapping(component, mappings);
            var collation = component.Property?.NativeFacts.SingleOrDefault()
                    ?.Collation
                ?? component.NativeValue?.Collation;

            await PrepareCollationAsync(scope, mapping, collation, cancellationToken)
                .ConfigureAwait(false);

            var first = NativeParameter(scope, mapping, collation, left[index], parameters, out var firstRoundtrip);
            var second = NativeParameter(scope, mapping, collation, right[index], parameters, out var secondRoundtrip);
            if (firstRoundtrip is not null)
            {
                representable.Add(firstRoundtrip);
                representable.Add(secondRoundtrip!);
            }

            equal[index] = $$"""({{first}} <=> {{second}})""";
            less[index] = LessThanSql(equal, index, first, second);
        }

        using var nativeObservation = scope.BeginNativeScalarObservation(cancellationToken);
        var sql = OrderingSql(equal, less, representable);

        RelationalDataReader? reader = null;
        Exception? failure = null;
        var result = 0;

        try
        {
            var dispatched = await MySqlGraphCommand
                .ReadProtectionAsync(
                    scope.Lease,
                    scope.Execution,
                    sql,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            reader = dispatched.Reader;
            var native = dispatched.NativeReader
                ?? throw Invariant("Canonical ordering has no genuine native scalar producer.");

            if (!await native
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invariant("Canonical ordering returned no actual native scalar row.");
            }

            scope.Execution.AcquireTransition();
            result = native.GetInt32(0);

            if (result == 2)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.InvalidRequest,
                    "A canonical operand is outside its actual native character-set domain.");
            }

            if (result is < -1 or > 1
                || await native
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Invariant("Canonical ordering returned an invalid native scalar result.");
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(scope.Boundary, reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        scope.Validate(cancellationToken);
        cache.StoreComparison(comparison, result);

        return result;
    }

    private static string LessThanSql(
        string[] equal,
        int index,
        string first,
        string second
    ) => $$"""
        ({{
            (index == 0
                ? string.Empty
                : $$"""{{string.Join(" AND ", equal.Take(index))}} AND """)
        }}{{first}} < {{second}})
        """;

    private static string OrderingSql(
        string[] equal,
        string[] less,
        List<string> representable
    )
    {
        var valid = representable.Count == 0
            ? "1"
            : string.Join(" AND ", representable);

        return $$"""
            SELECT CASE WHEN NOT ({{valid}}) THEN 2 WHEN {{string.Join(" AND ", equal)}} THEN 0 WHEN
             {{string.Join(" OR ", less)}} THEN -1 ELSE 1 END
            """;
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static string NativeEquality(
        MySqlGraphMutationScope scope,
        RelationalTypeMapping mapping,
        string? collation,
        object? left,
        object? right,
        List<MySqlGraphParameter> parameters
    )
    {
        var first = NativeParameter(scope, mapping, collation, left, parameters, out var firstRoundtrip);
        var second = NativeParameter(scope, mapping, collation, right, parameters, out var secondRoundtrip);

        return $$"""
            ({{
                (firstRoundtrip is null
                    ? string.Empty
                    : $$"""{{firstRoundtrip}} AND {{secondRoundtrip}} AND """)
            }}{{first}} <=> {{second}})
            """;
    }

    private static async Task PrepareCollationAsync(
        MySqlGraphMutationScope scope,
        RelationalTypeMapping mapping,
        string? collation,
        CancellationToken cancellationToken
    )
    {
        if ((mapping.Converter?.ProviderClrType ?? mapping.ClrType) == typeof(string)
            && collation is not null)
        {
            _ = await scope
                .GetNativeTableFactsCache()
                .GetCharacterSetAsync(collation, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    private static string NativeParameter(
        MySqlGraphMutationScope scope,
        RelationalTypeMapping mapping,
        string? collation,
        object? value,
        List<MySqlGraphParameter> parameters,
        out string? roundtrip
    )
    {
        var name = "literal" + parameters.Count.ToString(CultureInfo.InvariantCulture);
        parameters.Add(
            new MySqlGraphParameter(
                name,
                mapping,
                MySqlGraphNativeParameter.TrySnapshotReplay(value, mapping, out var replay)
                    ? replay
                    : GraphHostProofValueSnapshots.Snapshot(mapping.Comparer, value),
                value is null));

        var native = $$"""@{{name}}""";
        roundtrip = null;

        if ((mapping.Converter?.ProviderClrType ?? mapping.ClrType) == typeof(string)
            && collation is not null)
        {
            var helper = scope.Lease.Context.GetService<ISqlGenerationHelper>();
            var characterSet = scope
                .GetNativeTableFactsCache()
                .RequireCharacterSet(collation);

            var converted = $$"""CONVERT({{native}} USING {{helper.DelimitIdentifier(characterSet)}})""";
            roundtrip = $$"""
                (HEX(CONVERT({{native}} USING utf8mb4)) <=> HEX(CONVERT({{converted}} USING utf8mb4)))
                """;

            native = $$"""{{converted}} COLLATE {{helper.DelimitIdentifier(collation)}}""";
        }

        return native;
    }

    private static async ValueTask<bool> ReadNativeEqualitiesAsync(
        MySqlGraphMutationScope scope,
        IReadOnlyList<string> predicates,
        IReadOnlyList<MySqlGraphParameter> parameters,
        CancellationToken cancellationToken
    )
    {
        using var nativeObservation = scope.BeginNativeScalarObservation(cancellationToken);
        var accepted = false;

        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            var dispatched = await MySqlGraphCommand
                .ReadProtectionAsync(
                    scope.Lease,
                    scope.Execution,
                    $$"""SELECT {{string.Join(" AND ", predicates)}}""",
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            reader = dispatched.Reader;
            var native = dispatched.NativeReader
                ?? throw Invariant("Native structural equality has no genuine driver scalar producer.");

            if (!await native
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invariant("The native canonical literal comparison returned no evidence.");
            }

            scope.Execution.AcquireTransition();
            accepted = native.GetBoolean(0);

            if (await native
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invariant("The native canonical literal comparison returned ambiguous evidence.");
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(scope.Boundary, reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);

        scope.Validate(cancellationToken);

        return accepted;
    }

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
