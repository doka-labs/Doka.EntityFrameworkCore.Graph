namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphSetTable
{
    internal override string Quote(
        string name
    ) => Session
        .Context
        .GetService<ISqlGenerationHelper>()
        .DelimitIdentifier(name);

    private static string[] CompleteColumns(
        IReadOnlyList<string> selected
    ) => selected
        .Concat(s_completeColumns.Where(column => !selected.Contains(column)))

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private IEnumerable<string> GraphColumns()
        => _graphParts.Select((_, index) => "G" + index.ToString(CultureInfo.InvariantCulture));

    internal override IEnumerable<string> GraphValues() => _graphParts.Select((_, index) => $$"""
        @{{_parameterPrefix}}g{{
            index.ToString(CultureInfo.InvariantCulture)
        }}
        """);

    private IEnumerable<string> PrefixColumns() => (_installed
        ? s_installedPrefixColumns
        : s_transientPrefixColumns).Concat(GraphColumns());

    private IEnumerable<string> PrefixValues(
        string sequence
    ) => (_installed
        ? new[] { $$"""@{{_parameterPrefix}}op""", sequence }
        : [sequence]).Concat(GraphValues());

    private string ScopePredicate() => $$"""
        {{
            (_installed
                ? $$"""{{Quote("OperationId")}} = @{{_parameterPrefix}}op"""
                : "1 = 1")
        }}{{
            string.Concat(
                GraphColumns()
                    .Select((column, index) => $$"""
                         AND {{Quote(column)}} = @{{_parameterPrefix}}g{{
                             index.ToString(CultureInfo.InvariantCulture)
                         }}
                        """))
        }}
        """;

    private List<MySqlGraphParameter> ScopeParameters()
    {
        List<MySqlGraphParameter> result = [];
        if (_closureInstant is { } instant)
        {
            result.Add(instant);
        }

        if (_installed)
        {
            var owner = Session.Descriptor.Workset.Model.FindEntityType(Session.Descriptor.Workset.OwnerEntityName)!;
            result.Add(
                new MySqlGraphParameter(
                    _parameterPrefix + "op",
                    owner.FindProperty("OperationId")!.GetRelationalTypeMapping(),
                    _operation,
                    false));
        }

        // WHY: ScopeParameters appends _graphParts entries directly in their existing traversal order.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < _graphParts.Length; index++)
        {
            result.Add(
                new MySqlGraphParameter(
                    _parameterPrefix + "g" + index.ToString(CultureInfo.InvariantCulture),
                    _graphKey!.Components[index].NativeMapping!,
                    _graphParts[index],
                    false));
        }

        return result;
    }

    private Role RequireRole(
        string address
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        return _roles.TryGetValue(address, out var role)
            ? role
            : throw new InvalidOperationException("The result relation has no actual owned role at this address.");
    }

    private string Address(
        IEntityType entity
    ) => Session
        .Context
        .GetService<ISqlGenerationHelper>()
        .DelimitIdentifier(entity.GetTableName()!, entity.GetSchema());

    private async Task ExecuteExactAsync(
        string sql,
        IReadOnlyList<MySqlGraphParameter>? parameters,
        Action<int> completed,
        CancellationToken cancellationToken,
        bool compactCommand = false,
        string? setting = null
    )
    {
        // WHY: Native transitions rank, group and deduplicate by mapped keys of any length.
        sql = MySqlGraphExactSort.Apply(sql, Session.RuntimeFacts.IsMariaDb, setting);

        if (compactCommand && Session.MutationOwner?.Journal is { Definition.IsMySql: false } journal)
        {
            // WHY: Inspect diagnostics inside the same command. A separate SHOW can only observe
            // the most recent statement on the connection, including intervening interceptor work.
            var statement = MySqlGraphJournalWalk.CountStatement(sql);
            _context.Validate(cancellationToken);
            var count = await journal
                .ReadCountAsync(statement, parameters ?? [], cancellationToken)
                .ConfigureAwait(false);

            _context.Validate(cancellationToken);
            if (count < 0)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.QualificationUndetermined,
                    "A native operation-result transition has warnings or no exact warning proof.");
            }

            completed(count);

            return;
        }

        await _context
            .ExecuteAsync(sql, parameters, completed, cancellationToken)
            .ConfigureAwait(false);

        if (!await HasCleanDiagnosticsAsync(cancellationToken)
            .ConfigureAwait(false))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "A native operation-result transition has warnings or no exact warning proof.");
        }
    }

    private async Task<bool> HasCleanDiagnosticsAsync(
        CancellationToken cancellationToken
    )
    {
        RelationalDataReader? reader = null;
        Exception? failure = null;
        var clean = false;

        try
        {
            reader = await MySqlGraphCommand
                .ReadAsync(Session, "SHOW COUNT(*) WARNINGS", null, cancellationToken)
                .ConfigureAwait(false);

            clean = await reader
                    .DbDataReader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                && reader.DbDataReader.GetInt64(0) == 0;
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        _context.Validate(cancellationToken);

        return clean;
    }
}
