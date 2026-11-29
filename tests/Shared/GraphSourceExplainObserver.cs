namespace Doka.Graph.Testing;

/// <summary>Captures native plans before bounded source execution while temporary objects still exist.</summary>
internal sealed class GraphSourceExplainObserver : DbCommandInterceptor
{
    private readonly HashSet<string> _captured = new(StringComparer.Ordinal);
    private readonly List<GraphExplainDiagnostic> _diagnostics = [];
    private readonly Func<DbException, int?> _nativeError;
    private readonly Func<DbParameter, string?> _nativeType;

    private readonly string _prefix;

    // WHY: This linked source compiles in test assemblies with different global imports.
    private readonly JsonValueKind _rootKind;
    private readonly Func<DbCommand, string?> _shape;

    public GraphSourceExplainObserver(
        string prefix,
        JsonValueKind rootKind,
        Func<DbCommand, string?> shape,
        Func<DbParameter, string?> nativeType,
        Func<DbException, int?> nativeError
    )
    {
        _prefix = prefix;
        _rootKind = rootKind;
        _shape = shape;
        _nativeType = nativeType;
        _nativeError = nativeError;
    }

    /// <summary>Gets detached native plans and explicit diagnostic failures for captured source shapes.</summary>
    internal IReadOnlyList<GraphExplainDiagnostic> Diagnostics => _diagnostics.ToArray();

    /// <inheritdoc />
    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default
    )
    {
        var kind = _shape(command);

        if (kind is null
            || !_captured.Add(kind))
        {
            return result;
        }

        // WHY: This test-only command explains the exact bounded fixture SQL before any source reader opens.
        // It uses the same native session/transaction and never rewrites a production query or executes ANALYZE.
        var connection = command.Connection
            ?? throw new InvalidOperationException("A source diagnostic requires its actual native connection.");

        await using var explain = connection.CreateCommand();
        explain.CommandText = $$"""{{_prefix}}{{command.CommandText}}""";
        explain.CommandTimeout = command.CommandTimeout;
        explain.Transaction = command.Transaction;
        var parameters = new List<GraphExplainParameter>();

        for (var index = 0; index < command.Parameters.Count; index++)
        {
            var original = command.Parameters[index];

            if (original is not ICloneable cloneable
                || cloneable.Clone() is not DbParameter copy
                || copy.GetType() != original.GetType())
            {
                throw new InvalidOperationException("An exact source plan requires a cloned native parameter type.");
            }

            // WHY: Reconstructing only DbType loses provider-specific type facets and generic native parameters.
            // Clone the actual parameter, then detach mutable fixture buffers from the executing source command.
            copy.Value = original.Value is byte[] bytes
                ? bytes.ToArray()
                : original.Value;

            explain.Parameters.Add(copy);
            parameters.Add(
                new GraphExplainParameter(
                    copy.ParameterName,
                    copy.DbType.ToString(),
                    _nativeType(copy),
                    copy.Size,
                    copy.Precision,
                    copy.Scale,
                    copy.Value));
        }

        try
        {
            var value = await explain.ExecuteScalarAsync(cancellationToken);
            var json = value as string;
            string? error = null;

            if (json is null)
            {
                error = "EXPLAIN returned no textual JSON diagnostic.";
            }
            else
            {
                try
                {
                    using var document = JsonDocument.Parse(json);

                    if (document.RootElement.ValueKind != _rootKind)
                    {
                        error = "EXPLAIN returned an unexpected JSON root kind.";
                    }
                }
                catch (JsonException failure)
                {
                    error = failure.Message;
                }
            }

            _diagnostics.Add(new GraphExplainDiagnostic(kind, command.CommandText, parameters, json, null, error));
        }
        catch (DbException failure)
        {
            // WHY: Missing diagnostic support is reported verbatim, independently of graph correctness.
            _diagnostics.Add(
                new GraphExplainDiagnostic(
                    kind,
                    command.CommandText,
                    parameters,
                    null,
                    _nativeError(failure),
                    failure.Message));
        }

        return result;
    }
}

/// <summary>Retains the exact fixture parameter domain used for native plan compilation.</summary>
internal sealed record GraphExplainParameter(
    string Name,
    string DbType,
    string? NativeType,
    int Size,
    byte Precision,
    byte Scale,
    object? Value
);

/// <summary>Records a native source plan or its explicit diagnostic failure.</summary>
internal sealed record GraphExplainDiagnostic(
    string Shape,
    string Sql,
    IReadOnlyList<GraphExplainParameter> Parameters,
    string? Json,
    int? NativeError,
    string? DiagnosticError
);
