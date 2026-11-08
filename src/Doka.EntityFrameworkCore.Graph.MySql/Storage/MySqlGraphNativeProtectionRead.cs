using System.Collections.ObjectModel;

namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Owns one actual locking-table reader and its one-use native participation receipt.</summary>
/// <remarks>Only successful native dispatch, consumption and reader cleanup can establish the marker.</remarks>
internal sealed class MySqlGraphNativeProtectionRead : IAsyncDisposable
{
    private readonly MySqlGraphMutationScope _scope;
    private readonly MySqlGraphMutationTable _table;
    private string? _accessIndex;
    private IReadOnlyList<IProperty>? _accessPrefix;
    private Dictionary<IProperty, string?>? _alternativePrefixBindings;
    private CleanupState _cleanup;
    private CompletionState _completion;
    private bool _consumed;
    private Prefix? _nativePrefix;
    private MySqlDataReader? _nativeReader;
    private Dictionary<IProperty, string?>? _prefixBindings;
    private bool _qualified;
    private RelationalDataReader? _reader;

    private MySqlGraphNativeProtectionRead(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table
    )
    {
        _scope = scope;
        _table = table;
    }

    /// <summary>Gets the actual reader whose required scalar consumption belongs to its producer.</summary>
    internal RelationalDataReader Reader => _reader
        ?? throw Invariant("The actual native protection reader is not owned by this producer.");

    /// <summary>Closes this actual reader once without certifying failed or abandoned consumption.</summary>
    /// <remarks>Successful closure retains the pending frame until this exact native receipt completes.</remarks>
    public async ValueTask DisposeAsync()
    {
        if (_cleanup is CleanupState.Completed or CleanupState.Failed)
        {
            return;
        }

        if (_cleanup is CleanupState.Pending)
        {
            throw Invariant("The actual native protection reader is still performing its original cleanup.");
        }

        _cleanup = CleanupState.Pending;

        try
        {
            if (_reader is { } reader)
            {
                await reader
                    .DisposeAsync()
                    .ConfigureAwait(false);
            }

            _cleanup = CleanupState.Completed;
        }
        catch
        {
            _cleanup = CleanupState.Failed;

            throw;
        }
    }

    /// <summary>Requires the original driver reader while retaining EF's independent cleanup owner.</summary>
    internal MySqlDataReader RequireNativeReader() => _nativeReader
        ?? throw Invariant("The physical source requires its genuine original native protection reader.");

    /// <summary>Advances only the original native stream, retaining its failure before independent cleanup.</summary>
    internal async ValueTask<bool> ReadNativeAsync(
        CancellationToken cancellationToken
    )
    {
        var (owner, native) = RequireNativeStream();

        try
        {
            return await native
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            ObserveNativeStreamFailure(owner, native, primary);

            throw;
        }
    }

    /// <summary>Observes late native result failures without attributing Host getters or cleanup to ADO.</summary>
    internal async ValueTask<bool> NextNativeResultAsync(
        CancellationToken cancellationToken
    )
    {
        var (owner, native) = RequireNativeStream();

        try
        {
            return await native
                .NextResultAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            ObserveNativeStreamFailure(owner, native, primary);

            throw;
        }
    }

    private (RelationalDataReader Owner, MySqlDataReader Native) RequireNativeStream()
    {
        RequirePendingTable(_scope, _table);

        if (_cleanup is not CleanupState.NotStarted)
        {
            throw Invariant("The original native protection stream is already closing or closed.");
        }

        return (Reader, RequireNativeReader());
    }

    private void ObserveNativeStreamFailure(
        RelationalDataReader owner,
        MySqlDataReader native,
        Exception primary
    )
    {
        if (!ReferenceEquals(owner, _reader)
            || !ReferenceEquals(native, _nativeReader)
            || _cleanup is not CleanupState.NotStarted)
        {
            return;
        }

        try
        {
            _scope.Lease.ValidateNativeTransaction();

            if (MySqlGraphNativeCommandFailure.Capture(_scope.Lease, owner.CommandId, primary) is { } failure)
            {
                _scope.Boundary.RecordNativeCommandFailure(failure);
            }
        }
        catch (Exception)
        {
            // WHY: Optional origin evidence must not replace the native primary when its lease changed.
        }
    }

    /// <summary>Builds a locking read from an actual qualified table, complete predicates and mapped columns.</summary>
    internal static async ValueTask<MySqlGraphNativeProtectionRead> OpenAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty>? projection,
        IReadOnlyDictionary<IProperty, object?> values,
        string? forcedIndex,
        MySqlGraphWriterLock locking,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<IProperty, object?>? alternativeValues = null,
        Comparison? comparison = null
    )
    {
        var read = BeginRead(scope, table, cancellationToken);

        try
        {
            var statement = BuildRead(
                scope,
                table,
                projection,
                values,
                forcedIndex,
                locking,
                alternativeValues,
                comparison);

            return await read
                .DispatchAsync(statement.Sql, statement.Parameters, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            await read
                .AbortAsync(primary)
                .ConfigureAwait(false);

            throw;
        }
    }

    /// <summary>Appends one native mapped equality result for every finite declared comparison.</summary>
    internal static async ValueTask<MySqlGraphNativeProtectionRead> OpenComparedAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty>? projection,
        IReadOnlyDictionary<IProperty, object?> values,
        string? forcedIndex,
        MySqlGraphWriterLock locking,
        IReadOnlyList<Comparison> comparisons,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<IProperty, object?>? alternativeValues = null
    )
    {
        var read = BeginRead(scope, table, cancellationToken);

        try
        {
            var statement = BuildRead(
                scope,
                table,
                projection,
                values,
                forcedIndex,
                locking,
                alternativeValues,
                null,
                comparisons: comparisons);

            return await read
                .DispatchAsync(statement.Sql, statement.Parameters, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            await read
                .AbortAsync(primary)
                .ConfigureAwait(false);

            throw;
        }
    }

    /// <summary>Owns native guard preparation and the full locking range under the same actual producer.</summary>
    internal static ValueTask<(MySqlGraphNativeProtectionRead Read, string Index)> OpenRangeAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<IProperty, object?>? alternativeValues = null
    ) => OpenRangeAsync(scope, table, values, MySqlGraphWriterLock.Update, cancellationToken, alternativeValues);

    /// <summary>Retains the native prefix while acquiring the existing shared or update-lock projection.</summary>
    internal static async ValueTask<(MySqlGraphNativeProtectionRead Read, string Index)> OpenRangeAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        IReadOnlyDictionary<IProperty, object?> values,
        MySqlGraphWriterLock locking,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<IProperty, object?>? alternativeValues = null,
        IReadOnlyList<Comparison>? comparisons = null
    )
    {
        var read = BeginRead(scope, table, cancellationToken);

        try
        {
            var selected = Snapshot(values);
            var alternative = alternativeValues is null
                ? null
                : Snapshot(alternativeValues);

            var prefix = MySqlGraphNativeIndexQualification.GuardPrefix(
                table,
                selected.Keys.ToArray(),
                alternative?.Keys.ToArray());

            var index = await MySqlGraphNativeIndexQualification
                .QualifyIndexAsync(
                    scope,
                    table,
                    prefix,
                    read,
                    cancellationToken)
                .ConfigureAwait(false);

            read._accessPrefix = prefix;
            read._accessIndex = index;
            var forceIndex = await ForceQualifiedIndexAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            var projection = locking is MySqlGraphWriterLock.Share
                ? table.Properties
                : null;

            var statement = BuildRead(
                scope,
                table,
                projection,
                selected,
                index,
                locking,
                alternative,
                null,
                read,
                comparisons,
                forceIndex);

            try
            {
                await read
                    .DispatchAsync(statement.Sql, statement.Parameters, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (MySqlException native) when (locking is MySqlGraphWriterLock.Share
                && native.ErrorCode is MySqlErrorCode.BadFieldError)
            {
                // WHY: Only this generated mapped-source dispatch owns the missing-column failure.
                // It cannot establish a locator or marker; the outer abort preserves independent cleanup.
                throw new GraphQueryException(
                    GraphQueryFailureReason.UnsupportedCombination,
                    "The mapped physical source projection no longer matches its installed columns.",
                    native);
            }

            return (read, index);
        }
        catch (Exception primary)
        {
            await read
                .AbortAsync(primary)
                .ConfigureAwait(false);

            throw;
        }
    }

    /// <summary>Touches the actual table for locator metadata only after genuine native protection.</summary>
    internal static async ValueTask<MySqlGraphNativeProtectionRead> OpenLocatorMetadataAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        CancellationToken cancellationToken
    )
    {
        scope.Validate(cancellationToken);

        if (!scope.Boundary.HasQualifiedRollbackMarker)
        {
            throw Invariant("Locator metadata requires this frame's already qualified rollback marker.");
        }

        var read = BeginRead(scope, table, cancellationToken);

        try
        {
            var index = scope
                .Lease
                .Context
                .GetService<ISqlGenerationHelper>()
                .DelimitIdentifier("PRIMARY");

            var sql = $$"""
                SELECT 1 FROM {{table.Address}} FORCE INDEX ({{index}}) WHERE 1 = 0 LOCK IN SHARE MODE
                """;

            return await read
                .DispatchAsync(sql, Array.Empty<MySqlGraphParameter>(), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            await read
                .AbortAsync(primary)
                .ConfigureAwait(false);

            throw;
        }
    }

    private static (string Sql, IReadOnlyList<MySqlGraphParameter> Parameters) BuildRead(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty>? projection,
        IReadOnlyDictionary<IProperty, object?> values,
        string? forcedIndex,
        MySqlGraphWriterLock locking,
        IReadOnlyDictionary<IProperty, object?>? alternativeValues,
        Comparison? comparison,
        MySqlGraphNativeProtectionRead? prefixOwner = null,
        IReadOnlyList<Comparison>? comparisons = null,
        bool forceIndex = true
    )
    {
        var parameters = new List<MySqlGraphParameter>();
        var selected = Snapshot(values);
        var predicate = table.Match(selected, parameters);
        Dictionary<IProperty, object?>? alternative = null;

        if (alternativeValues is not null)
        {
            alternative = Snapshot(alternativeValues);
            predicate = $$"""({{predicate}}) OR ({{table.Match(alternative, parameters)}})""";
        }

        prefixOwner?.PrepareNativePrefix(selected, alternative, parameters);

        var columns = projection is null
            ? "1"
            : string.Join(", ", projection.Select(property => table.Column(property)));

        if (projection is { Count: 0 })
        {
            throw Invariant("A native protection projection must contain mapped columns or use the constant form.");
        }

        if (comparison is not null)
        {
            parameters.Add(
                new MySqlGraphParameter(
                    "expected",
                    comparison.ExpectedProperty.GetRelationalTypeMapping(),
                    MySqlGraphProjection.Snapshot(comparison.ExpectedProperty, comparison.Value),
                    comparison.ExpectedProperty.IsNullable));

            columns += $$""", ({{table.Column(comparison.Column)}} <=> @expected)""";
        }

        if (comparisons is { Count: > 0 })
        {
            var comparedColumns = new StringBuilder(columns);

            // WHY: Append comparisons SQL fragments in their current coordinate order within BuildRead.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var position = 0; position < comparisons.Count; position++)
            {
                var item = comparisons[position];

                if (!table.Properties.Contains(item.Column)
                    || !ReferenceEquals(item.ExpectedProperty.DeclaringType.Model, table.Metadata.Model))
                {
                    throw Invariant("A native comparison requires actual mapped table and expected properties.");
                }

                var name = "comparison" + parameters.Count.ToString(CultureInfo.InvariantCulture);
                parameters.Add(
                    new MySqlGraphParameter(
                        name,
                        item.ExpectedProperty.GetRelationalTypeMapping(),
                        MySqlGraphProjection.Snapshot(item.ExpectedProperty, item.Value),
                        item.ExpectedProperty.IsNullable));

                comparedColumns
                    .Append(", (")
                    .Append(table.Column(item.Column))
                    .Append(" <=> @")
                    .Append(name)
                    .Append(')');
            }

            columns = comparedColumns.ToString();
        }

        var index = forcedIndex is null
            ? null
            : scope
                .Lease
                .Context
                .GetService<ISqlGenerationHelper>()
                .DelimitIdentifier(forcedIndex);

        var columnsSql = columns;
        var addressSql = table.Address;
        var indexHintSql = MySqlGraphWriterSourceQuery.IndexHintSql(index, forceIndex);
        var predicateSql = predicate;
        var lockingSql = locking is MySqlGraphWriterLock.Update
            ? " FOR UPDATE"
            : " LOCK IN SHARE MODE";

        var sql = $$"""
            SELECT {{columnsSql}} FROM {{addressSql}}{{indexHintSql}} WHERE {{predicateSql}}{{lockingSql}}
            """;

        return (sql, parameters);
    }

    /// <summary>Opens one bounded actual-table page without treating its limit as full-range protection.</summary>
    internal static async ValueTask<MySqlGraphNativeProtectionRead> OpenPageAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> projection,
        IReadOnlyDictionary<IProperty, object?> values,
        string forcedIndex,
        IReadOnlyList<IProperty> locator,
        IReadOnlyList<object?>? after,
        int maximum,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<IProperty, object?>? alternativeValues = null,
        IReadOnlyList<Comparison>? comparisons = null
    )
    {
        var read = BeginRead(scope, table, cancellationToken);

        try
        {
            var statement = BuildPage(
                scope,
                table,
                projection,
                values,
                forcedIndex,
                locator,
                after,
                maximum,
                alternativeValues,
                comparisons);

            return await read
                .DispatchAsync(statement.Sql, statement.Parameters, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            await read
                .AbortAsync(primary)
                .ConfigureAwait(false);

            throw;
        }
    }

    private static (string Sql, IReadOnlyList<MySqlGraphParameter> Parameters) BuildPage(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> projection,
        IReadOnlyDictionary<IProperty, object?> values,
        string forcedIndex,
        IReadOnlyList<IProperty> locator,
        IReadOnlyList<object?>? after,
        int maximum,
        IReadOnlyDictionary<IProperty, object?>? alternativeValues,
        IReadOnlyList<Comparison>? comparisons
    )
    {
        ValidatePage(table, projection, locator, maximum);
        var parameters = new List<MySqlGraphParameter>();
        var predicate = table.Match(Snapshot(values), parameters, "p");

        if (alternativeValues is not null)
        {
            predicate = $$"""
                ({{predicate}}) OR ({{
                    table.Match(Snapshot(alternativeValues), parameters, "p")
                }})
                """;
        }

        return BuildPageSql(
            scope,
            table,
            projection,
            predicate,
            parameters,
            forcedIndex,
            locator,
            after,
            maximum,
            comparisons);
    }

    /// <summary>Replays an acquired native prefix while opening one bounded actual-table page.</summary>
    internal static async ValueTask<MySqlGraphNativeProtectionRead> OpenPageAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> projection,
        Prefix prefix,
        string forcedIndex,
        IReadOnlyList<IProperty> locator,
        IReadOnlyList<object?>? after,
        int maximum,
        CancellationToken cancellationToken,
        IReadOnlyList<Comparison>? comparisons = null,
        MySqlGraphPhysicalSource.Page? upper = null
    )
    {
        var read = BeginRead(scope, table, cancellationToken);

        try
        {
            ValidatePage(table, projection, locator, maximum);
            var parameters = new List<MySqlGraphParameter>();
            var predicate = prefix.Match(scope, table, parameters, "p");

            if (upper is not null
                && !ReferenceEquals(prefix, upper.Range.RequirePrefix(scope, table.Metadata)))
            {
                throw Invariant("The native upper locator belongs to another acquired physical prefix.");
            }

            var forceIndex = await ForceQualifiedIndexAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            var statement = BuildPageSql(
                scope,
                table,
                projection,
                predicate,
                parameters,
                forcedIndex,
                locator,
                after,
                maximum,
                comparisons,
                upper,
                forceIndex);

            return await read
                .DispatchAsync(statement.Sql, statement.Parameters, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            await read
                .AbortAsync(primary)
                .ConfigureAwait(false);

            throw;
        }
    }

    /// <summary>Observes one fresh native maximum without opening a forward suffix beyond its scope.</summary>
    internal static async ValueTask<MySqlGraphNativeProtectionRead> OpenMaximumAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        Prefix prefix,
        string forcedIndex,
        IReadOnlyList<IProperty> locator,
        IReadOnlyList<object?>? after,
        CancellationToken cancellationToken
    )
    {
        var read = BeginRead(scope, table, cancellationToken);

        try
        {
            ValidatePage(table, locator, locator, 1);
            var parameters = new List<MySqlGraphParameter>();
            var predicate = prefix.Match(scope, table, parameters, "p");
            var index = scope
                .Lease
                .Context
                .GetService<ISqlGenerationHelper>()
                .DelimitIdentifier(forcedIndex);

            var forceIndex = await ForceQualifiedIndexAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            var maximum = MySqlGraphWriterSourceQuery
                .SelectSql(
                    table,
                    locator,
                    [],
                    parameters,
                    index,
                    forceIndex: forceIndex)
                .Append(" WHERE (")
                .Append(predicate)
                .Append(") ORDER BY ")
                .AppendJoin(", ", locator.Select(property => $$"""{{table.Column(property, "p")}} DESC"""))
                .Append(" LIMIT 1 FOR UPDATE");

            var advance = after is null
                ? "TRUE"
                : MySqlGraphWriterSourceQuery.AfterSql(
                    locator,
                    after,
                    property => table.Column(property, "maximum"),
                    parameters);

            var sql = $$"""
                SELECT `maximum`.*, (CASE WHEN {{advance}} THEN TRUE ELSE FALSE END) AS __doka_advance
                 FROM ({{maximum}}) AS `maximum`
                """;

            return await read
                .DispatchAsync(sql, parameters, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            await read
                .AbortAsync(primary)
                .ConfigureAwait(false);

            throw;
        }
    }

    private static void ValidatePage(
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> projection,
        IReadOnlyList<IProperty> locator,
        int maximum
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum);

        if (projection.Count == 0
            || locator.Count == 0
            || !locator.SequenceEqual(
                table.Metadata.FindPrimaryKey()
                    ?.Properties
                ?? [])
            || projection.Any(property => !table.Properties.Contains(property)))
        {
            throw Invariant("A native physical page requires actual mapped columns and a complete locator.");
        }
    }

    private static (string Sql, IReadOnlyList<MySqlGraphParameter> Parameters) BuildPageSql(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> projection,
        string predicate,
        List<MySqlGraphParameter> parameters,
        string forcedIndex,
        IReadOnlyList<IProperty> locator,
        IReadOnlyList<object?>? after,
        int maximum,
        IReadOnlyList<Comparison>? comparisons,
        MySqlGraphPhysicalSource.Page? upper = null,
        bool forceIndex = true
    )
    {
        var index = scope
            .Lease
            .Context
            .GetService<ISqlGenerationHelper>()
            .DelimitIdentifier(forcedIndex);

        if (comparisons is not null)
        {
            // WHY: BuildPageSql checks comparisons in stored order and stops at the first invalid coordinate.
            // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
            for (var position = 0; position < comparisons.Count; position++)
            {
                var comparison = comparisons[position];

                if (!table.Properties.Contains(comparison.Column)
                    || !ReferenceEquals(comparison.ExpectedProperty.DeclaringType.Model, table.Metadata.Model))
                {
                    throw Invariant("A physical comparison requires actual mapped native model properties.");
                }
            }
        }

        var sql = MySqlGraphWriterSourceQuery.SelectSql(
            table,
            projection,
            comparisons ?? [],
            parameters,
            index,
            forceIndex: forceIndex);

        sql
            .Append(" WHERE (")
            .Append(predicate)
            .Append(')');

        if (table.Metadata.FindDiscriminatorProperty() is { } discriminator)
        {
            // WHY: A selected leaf uses only its intrinsic EF type identity. The initial range
            // remains unfiltered so moves into that leaf stay covered by the acquired native locks.
            var intrinsic = new Dictionary<IProperty, object?>
            {
                [discriminator] = MySqlGraphProjection.Snapshot(
                    discriminator,
                    table.Metadata.GetDiscriminatorValue()),
            };

            sql
                .Append(" AND (")
                .Append(table.Match(intrinsic, parameters, "p"))
                .Append(')');
        }

        if (after is not null)
        {
            sql
                .Append(" AND ")
                .Append(
                    MySqlGraphWriterSourceQuery.AfterSql(
                        locator,
                        after,
                        property => table.Column(property, "p"),
                        parameters));
        }

        if (upper is not null)
        {
            upper.RequireMaximum(scope, table);
            var names = new string[locator.Count];
            var before = new string[locator.Count];
            var equal = new string[locator.Count];

            for (var position = 0; position < locator.Count; position++)
            {
                var property = locator[position];
                var name = "upper" + parameters.Count.ToString(CultureInfo.InvariantCulture);
                parameters.Add(
                    upper
                        .ProviderOperand(0, property)
                        .Parameter(property, name));

                names[position] = $$"""@{{name}}""";
                equal[position] = $$"""{{table.Column(property, "p")}} = {{names[position]}}""";
                before[position] = $$"""
                    ({{
                        string.Join(
                            " AND ",
                            equal
                                .Take(position)
                                .Append(
                                    $$"""{{table.Column(property, "p")}} < {{names[position]}}"""))
                    }})
                    """;
            }

            var selected = sql.ToString();
            var strict = $$"""
                {{selected}} AND ({{string.Join(" OR ", before)}}) ORDER BY {{
                    string.Join(", ", locator.Select(property => table.Column(property, "p")))
                }} LIMIT {{
                    maximum.ToString(CultureInfo.InvariantCulture)
                }} FOR UPDATE
                """;

            var point = $$"""{{selected}} AND ({{string.Join(" AND ", equal)}}) FOR UPDATE""";

            // WHY: An open suffix can lock the next graph's first parent. The strict interval
            // stops at an actual owned row; its separate exact point preserves that final row.
            return ($$"""
                SELECT `bounded`.* FROM (({{strict}}) UNION ALL ({{point}})) AS `bounded` ORDER BY {{
                    string.Join(", ", locator.Select(property => table.Column(property, "bounded")))
                }}
                 LIMIT {{
                     maximum.ToString(CultureInfo.InvariantCulture)
                 }}
                """, parameters);
        }

        sql
            .Append(" ORDER BY ")
            .AppendJoin(", ", locator.Select(property => table.Column(property, "p")))
            .Append(" LIMIT ")
            .Append(maximum.ToString(CultureInfo.InvariantCulture))
            .Append(" FOR UPDATE");

        return (sql.ToString(), parameters);
    }

    /// <summary>Selects the observed engine's hint policy for qualified ranges and acquired physical pages.</summary>
    private static async ValueTask<bool> ForceQualifiedIndexAsync(
        MySqlGraphMutationScope scope,
        CancellationToken cancellationToken
    )
    {
        // WHY: MySQL FORCE INDEX can skip multi-range costing and choose a full index scan,
        // retaining foreign next-key locks. USE preserves the qualified index allowlist without
        // that FORCE-only shortcut. Native draining and catalog proof remain the protection authority;
        // neither hint guarantees a universal access plan. MariaDB retains its qualified FORCE route.
        var facts = await scope
            .GetRuntimeFactsAsync(cancellationToken)
            .ConfigureAwait(false);

        return facts.IsMariaDb;
    }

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
        CancellationToken cancellationToken
    )
    {
        RequirePendingTable(_scope, _table);
        var facts = await _scope
            .GetRuntimeFactsAsync(cancellationToken)
            .ConfigureAwait(false);

        await facts
            .EnsureTransactionalAsync(_scope.Lease, _scope.Execution, [_table.Metadata], cancellationToken)
            .ConfigureAwait(false);

        await MySqlGraphCommand
            .ReadProtectionAsync(
                _scope.Lease,
                _scope.Execution,
                sql,
                parameters,
                this,
                cancellationToken)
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

    private async ValueTask AbortAsync(
        Exception primary
    ) => await MySqlGraphMutationCleanup
        .DisposeAsync(_scope.Boundary, this, primary)
        .ConfigureAwait(false);

    /// <summary>Establishes the shared boundary only after successful required reading and disposal.</summary>
    internal async ValueTask CompleteAsync(
        CancellationToken cancellationToken
    )
    {
        BeginCompletion();

        // WHY: The original producer remains pending across cleanup and this handoff.
        // An earlier ready marker cannot authorize effects while its native work is unfinished.
        MySqlGraphMutationScope.ProtectionCompletion? pending = null;

        try
        {
            pending = _scope.BeginProtectionCompletion(this, cancellationToken);
            await MySqlGraphNativeTableFacts
                .RequireProtectedInnoDbTableAsync(_scope, _table, cancellationToken)
                .ConfigureAwait(false);

            await EstablishCompletionAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            await AbortAsync(primary)
                .ConfigureAwait(false);

            throw;
        }
        finally
        {
            pending?.Dispose();
            ReleaseClosedOwner();
        }
    }

    /// <summary>Completes only the actual access prefix and index qualified by this range producer.</summary>
    internal ValueTask<MySqlGraphNativeLocator> CompleteLocatorAsync(
        CancellationToken cancellationToken
    )
    {
        var prefix = _accessPrefix ?? throw Invariant("The native range has no actual qualified access prefix.");
        var index = _accessIndex ?? throw Invariant("The native range has no actual qualified access index.");

        return CompleteLocatorAsync(prefix, index, cancellationToken);
    }

    /// <summary>Returns actual post-MDL locator proof only after the same native receipt completes.</summary>
    internal async ValueTask<MySqlGraphNativeLocator> CompleteLocatorAsync(
        IReadOnlyList<IProperty> prefix,
        string index,
        CancellationToken cancellationToken
    )
    {
        BeginCompletion();
        MySqlGraphMutationScope.ProtectionCompletion? pending = null;

        try
        {
            pending = _scope.BeginProtectionCompletion(this, cancellationToken);

            if (_accessPrefix is { } actual)
            {
                if (actual.Count != prefix.Count
                    || !StringComparer.Ordinal.Equals(_accessIndex, index))
                {
                    throw Invariant("The native locator completion differs from its actual qualified access path.");
                }

                // WHY: CompleteLocatorAsync checks actual in stored order and stops at the first invalid coordinate.
                // ReSharper disable once LoopCanBeConvertedToQuery
                for (var position = 0; position < actual.Count; position++)
                {
                    if (!ReferenceEquals(actual[position], prefix[position]))
                    {
                        throw Invariant("The native locator completion substituted its actual access prefix.");
                    }
                }
            }

            await MySqlGraphNativeTableFacts
                .RequireProtectedInnoDbTableAsync(_scope, _table, cancellationToken)
                .ConfigureAwait(false);

            var locator = await MySqlGraphNativeLocator
                .QualifyAsync(
                    _scope,
                    _table,
                    prefix,
                    index,
                    this,
                    cancellationToken)
                .ConfigureAwait(false);

            await EstablishCompletionAsync(cancellationToken)
                .ConfigureAwait(false);

            _completion = CompletionState.LocatorCompleted;

            return locator;
        }
        catch (Exception primary)
        {
            await AbortAsync(primary)
                .ConfigureAwait(false);

            throw;
        }
        finally
        {
            pending?.Dispose();
            ReleaseClosedOwner();
        }
    }

    private void BeginCompletion()
    {
        if (_completion is not CompletionState.NotStarted
            || _cleanup is CleanupState.Pending)
        {
            throw Invariant("The actual native protection reader has already attempted completion.");
        }

        _completion = CompletionState.Pending;
    }

    private async ValueTask EstablishCompletionAsync(
        CancellationToken cancellationToken
    )
    {
        _scope.Validate(cancellationToken);
        _qualified = true;
        await _scope
            .EstablishRollbackMarkerAsync(this, cancellationToken)
            .ConfigureAwait(false);

        _completion = CompletionState.Completed;
    }

    /// <summary>Requires the actual new producer before it reserves this frame's existing pending owner.</summary>
    internal void RequireOpeningOwner(
        MySqlGraphMutationScope scope
    )
    {
        RequireTableOwner(scope, _table);

        if (_reader is not null
            || _cleanup is not CleanupState.NotStarted
            || _completion is not CompletionState.NotStarted)
        {
            throw Invariant("The actual protection producer cannot reserve another native read lifetime.");
        }
    }

    /// <summary>Reads complete-PK groups on an acquired range without truncating match evidence.</summary>
    internal static async ValueTask<MySqlGraphNativeProtectionRead> OpenPointsAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        MySqlGraphNativeLocator locator,
        IReadOnlyList<IProperty> projection,
        Prefix prefix,
        IReadOnlyList<MySqlGraphPhysicalSource.PointGroup> groups,
        CancellationToken cancellationToken
    )
    {
        var read = BeginRead(scope, table, cancellationToken);

        try
        {
            locator.RequireCurrent(scope, table);

            if (projection.Count == 0
                || projection.Any(property => !table.Properties.Contains(property)))
            {
                throw Invariant("A native point result requires its actual mapped scalar projection.");
            }

            var parameters = new List<MySqlGraphParameter>();
            var predicate = prefix.Match(scope, table, parameters, "p");

            var index = scope
                .Lease
                .Context
                .GetService<ISqlGenerationHelper>()
                .DelimitIdentifier("PRIMARY");

            var forceIndex = await ForceQualifiedIndexAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            var selected = MySqlGraphWriterSourceQuery.SelectPointSql(
                table,
                projection,
                groups,
                parameters,
                index,
                forceIndex);

            var sql = selected
                .Sql
                .Append(" WHERE (")
                .Append(predicate)
                .Append(") AND ")
                .Append(selected.Predicate);

            if (table.Metadata.FindDiscriminatorProperty() is { } discriminator)
            {
                var intrinsic = new Dictionary<IProperty, object?>
                {
                    [discriminator] = MySqlGraphProjection.Snapshot(
                        discriminator,
                        table.Metadata.GetDiscriminatorValue()),
                };

                sql
                    .Append(" AND (")
                    .Append(table.Match(intrinsic, parameters, "p"))
                    .Append(')');
            }

            var primary = table.Metadata.FindPrimaryKey()
                    ?.Properties
                ?? throw Invariant("The qualified native point source lost its actual primary-key metadata.");

            var repeatedSlots = (long)primary.Count
                * groups.Sum(group => group.Reverse is null
                    ? 1
                    : 2);

            // WHY: A named point slot is reused in SELECT and WHERE. Native preparation can
            // expand those references into separate positional inputs even though values are sealed once.
            if (parameters.Count + repeatedSlots > ushort.MaxValue)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.UnsupportedCombination,
                    "The complete point lookup exceeds the native parameter ceiling.");
            }

            sql
                .Append(" ORDER BY ")
                .AppendJoin(", ", primary.Select(property => table.Column(property, "p")))
                .Append(" FOR UPDATE");

            return await read
                .DispatchAsync(sql.ToString(), parameters, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            await read
                .AbortAsync(primary)
                .ConfigureAwait(false);

            throw;
        }
    }

    /// <summary>Requires the exact still-pending native producer for read-aware catalog preparation.</summary>
    internal void RequirePendingTable(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table
    )
    {
        RequireTableOwner(scope, table);
        scope.RequirePendingProtectionRead(this);

        if (_consumed
            || _completion is CompletionState.Completed
                or CompletionState.LocatorCompleted
                or CompletionState.Failed)
        {
            throw Invariant("The actual native protection producer no longer owns pending table observation.");
        }
    }

    /// <summary>Requires original-reader cleanup while the same table producer is still pending.</summary>
    internal void RequireClosedTable(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table
    )
    {
        RequirePendingTable(scope, table);
        RequireClosedNativeReader(scope);
    }

    /// <summary>Requires completed native proof on its unchanged frame without retaining driver buffers.</summary>
    internal void RequireCompletedTable(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table
    )
    {
        RequireTableOwner(scope, table);

        if (_completion is not (CompletionState.Completed or CompletionState.LocatorCompleted)
            || !_consumed
            || !_qualified
            || _cleanup is not CleanupState.Completed)
        {
            throw Invariant("The native table producer has not completed its genuine protection receipt.");
        }

        scope.Validate(CancellationToken.None);
    }

    private void RequireTableOwner(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table
    )
    {
        if (!ReferenceEquals(_scope, scope)
            || !ReferenceEquals(_table.Metadata, table.Metadata)
            || !_table.Store.Equals(table.Store)
            || !ReferenceEquals(_table.Metadata.Model, scope.Lease.Context.Model))
        {
            throw Invariant("The actual native protection table belongs to another frame or mapped table.");
        }
    }

    /// <summary>Requires this once-started closed producer before the scope lends its completion lifetime.</summary>
    internal void RequireCompletionOwner(
        MySqlGraphMutationScope scope
    )
    {
        RequireClosedNativeReader(scope);

        if (_completion is not CompletionState.Pending)
        {
            throw Invariant("The native protection producer has not begun its own completion attempt.");
        }
    }

    /// <summary>Consumes this real completed producer once on its unchanged native frame.</summary>
    internal void Consume(
        MySqlGraphMutationScope scope
    )
    {
        RequireClosedNativeReader(scope);

        if (_completion is not CompletionState.Pending
            || !_qualified)
        {
            throw Invariant("The native protection reader has not completed actual physical-table qualification.");
        }

        _consumed = true;
    }

    private void RequireClosedNativeReader(
        MySqlGraphMutationScope scope
    )
    {
        if (!ReferenceEquals(_scope, scope)
            || _consumed
            || _cleanup is not CleanupState.Completed
            || _nativeReader is not { IsClosed: true })
        {
            throw Invariant("The rollback boundary requires its genuine completed native protection reader.");
        }

        scope.Validate(CancellationToken.None);
    }

    /// <summary>Abandons only a finished cleanup; successful closure stays pending for its typed completion.</summary>
    internal void Abandon()
    {
        if (_cleanup is not (CleanupState.Completed or CleanupState.Failed))
        {
            return;
        }

        _completion = CompletionState.Failed;
        _prefixBindings = null;
        _alternativePrefixBindings = null;
        _nativePrefix = null;
        ReleaseClosedOwner();
        _scope.EndProtectionRead(this);
    }

    private void ReleaseClosedOwner()
    {
        if (_cleanup is CleanupState.Completed or CleanupState.Failed)
        {
            _reader = null;
            _nativeReader = null;
            _accessPrefix = null;
            _accessIndex = null;
        }
    }

    private static Dictionary<IProperty, object?> Snapshot(
        IReadOnlyDictionary<IProperty, object?> values
    )
    {
        var result = new Dictionary<IProperty, object?>(values.Count);

        foreach (var (property, value) in values)
        {
            result.Add(property, MySqlGraphNativeParameter.SnapshotMappedValue(property, value));
        }

        return result;
    }

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    /// <summary>Describes one native mapped comparison without accepting arbitrary SQL projections.</summary>
    internal sealed record Comparison(
        IProperty Column,
        IProperty ExpectedProperty,
        object? Value
    );

    /// <summary>Replays exact native prefix operands under their original completed read and frame.</summary>
    internal sealed class Prefix
    {
        private readonly Dictionary<IProperty, object?>? _alternative;
        private readonly MySqlGraphNativeProtectionRead _origin;
        private readonly Dictionary<IProperty, object?> _values;

        private Prefix(
            MySqlGraphNativeProtectionRead origin,
            Dictionary<IProperty, object?> values,
            Dictionary<IProperty, object?>? alternative
        )
        {
            _origin = origin;
            _values = values;
            _alternative = alternative;
        }

        internal static Prefix Capture(
            MySqlGraphNativeProtectionRead origin,
            MySqlGraphCommandExecutionObservation.Producer producer,
            DbCommand command,
            DbDataReader reader
        )
        {
            origin.RequirePendingTable(origin._scope, origin._table);

            if (origin._reader is not { } owner
                || origin._nativeReader is null
                || !ReferenceEquals(owner.DbCommand, command)
                || !ReferenceEquals(owner.DbDataReader, reader)
                || origin._prefixBindings is not { } bindings)
            {
                throw Invariant("The retained native prefix requires its exact actual reader and mapped slots.");
            }

            var values = CaptureBindings(bindings, producer, command, reader);
            var alternative = origin._alternativePrefixBindings is { } alternativeBindings
                ? CaptureBindings(alternativeBindings, producer, command, reader)
                : null;

            origin.RequirePendingTable(origin._scope, origin._table);

            return new Prefix(origin, values, alternative);
        }

        private static Dictionary<IProperty, object?> CaptureBindings(
            Dictionary<IProperty, string?> bindings,
            MySqlGraphCommandExecutionObservation.Producer producer,
            DbCommand command,
            DbDataReader reader
        )
        {
            var values = new Dictionary<IProperty, object?>(bindings.Count);

            foreach (var (property, name) in bindings)
            {
                // WHY: A model-null predicate has no input. A converted native NULL still
                // owns a nonnull replay operand, preserving its original equality predicate.
                values.Add(
                    property,
                    name is null
                        ? null
                        : producer.CaptureProtectionInput(
                            command,
                            reader,
                            $$"""@{{name}}""",
                            property.GetRelationalTypeMapping()));
            }

            return values;
        }

        /// <summary>Requires the original completed read on the same mapped table and native epoch.</summary>
        internal void RequireCurrent(
            MySqlGraphMutationScope scope,
            MySqlGraphMutationTable table
        )
        {
            _origin.RequireCompletedTable(scope, table);

            if (_origin._completion is not CompletionState.LocatorCompleted)
            {
                throw Invariant("The native prefix requires its original successful locator completion.");
            }
        }

        /// <summary>Retains only the original primary branch without changing its native inputs.</summary>
        internal Prefix Primary(
            MySqlGraphMutationScope scope,
            MySqlGraphMutationTable table
        )
        {
            RequireCurrent(scope, table);

            return new Prefix(_origin, Snapshot(_values), null);
        }

        /// <summary>Retains only the actual original alternative branch of an undirected native prefix.</summary>
        internal Prefix Alternative(
            MySqlGraphMutationScope scope,
            MySqlGraphMutationTable table
        )
        {
            RequireCurrent(scope, table);

            return _alternative is { } alternative
                ? new Prefix(_origin, Snapshot(alternative), null)
                : throw Invariant("The acquired native prefix has no original alternative branch.");
        }

        /// <summary>Detaches one genuine branch for conjunction with additional qualified mapped operands.</summary>
        internal IReadOnlyDictionary<IProperty, object?> BindValues(
            MySqlGraphMutationScope scope,
            MySqlGraphMutationTable table
        )
        {
            RequireCurrent(scope, table);

            if (_alternative is not null)
            {
                throw Invariant("Native bound values require one explicit original prefix branch.");
            }

            return new ReadOnlyDictionary<IProperty, object?>(Snapshot(_values));
        }

        /// <summary>Replays one actual completed bound input as a complete point's predicate coordinate.</summary>
        internal MySqlGraphParameter PointParameter(
            MySqlGraphMutationScope scope,
            MySqlGraphMutationTable table,
            IProperty property,
            string name
        )
        {
            RequireCurrent(scope, table);

            if (_alternative is not null
                || !_values.TryGetValue(property, out var value))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.UnsupportedCombination,
                    "A point prefix input requires one explicit captured branch and its actual mapped property.");
            }

            var mapping = property.GetRelationalTypeMapping();
            var replay = MySqlGraphNativeParameter.PointReplay(value, mapping);

            return new MySqlGraphParameter(name, mapping, replay, property.IsNullable);
        }

        /// <summary>Renders both genuine native prefixes without invoking Host model snapshots or converters.</summary>
        internal string Match(
            MySqlGraphMutationScope scope,
            MySqlGraphMutationTable table,
            List<MySqlGraphParameter> parameters,
            string? alias = null
        )
        {
            RequireCurrent(scope, table);
            var predicate = table.Match(_values, parameters, alias);

            return _alternative is null
                ? predicate
                : $$"""({{predicate}}) OR ({{table.Match(_alternative, parameters, alias)}})""";
        }

        /// <summary>Renders the same native branches as indexed arguments for an ordinary SQL root.</summary>
        internal string MatchSqlRoot(
            MySqlGraphMutationScope scope,
            MySqlGraphMutationTable table,
            List<MySqlGraphParameter> parameters,
            string? alias = null
        )
        {
            RequireCurrent(scope, table);
            var predicate = table.MatchSqlRoot(_values, parameters, alias);

            return _alternative is null
                ? predicate
                : $$"""({{predicate}}) OR ({{table.MatchSqlRoot(_alternative, parameters, alias)}})""";
        }
    }

    private enum CleanupState : byte
    {
        NotStarted,
        Pending,
        Completed,
        Failed,
    }

    private enum CompletionState : byte
    {
        NotStarted,
        Pending,
        Completed,
        LocatorCompleted,
        Failed,
    }
}
