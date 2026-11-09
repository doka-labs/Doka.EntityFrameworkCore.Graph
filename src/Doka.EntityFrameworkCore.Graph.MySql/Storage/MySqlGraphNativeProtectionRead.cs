namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Owns one actual locking-table reader and its one-use native participation receipt.</summary>
/// <remarks>Only successful native dispatch, consumption and reader cleanup can establish the marker.</remarks>
internal sealed partial class MySqlGraphNativeProtectionRead : IAsyncDisposable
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
