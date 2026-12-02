namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Reads transactional process-index freshness without persisting point or ordered-index payloads.</summary>
internal sealed class GraphNodeIndexRevision<TGraphKey, TNodeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    private readonly GraphNodeIndexBinding<TGraphKey, TNodeKey> _binding;

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private readonly Dictionary<IProperty, object?> _scope;
    private readonly GraphRelationalReadSession _session;
    private readonly GraphRelationalMutationTable _table;

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    internal GraphNodeIndexRevision(
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding,
        GraphRelationalReadSession session
    )
    {
        _binding = binding;
        _session = session;
        var owner = binding.Descriptor.RevisionOwner
            ?? throw new GraphMappingException("A live process index has no mapped transactional revision owner.");

        var context = binding.Host.Context;
        _table = new GraphRelationalMutationTable(
            context.Model.FindEntityType(owner.EntityName)
            ?? throw new GraphMappingException("The process-index revision owner is missing."),
            context.GetService<ISqlGenerationHelper>());

        _scope = new Dictionary<IProperty, object?> { [Property("IndexSlot")] = 0 };
        var source =
            binding.Execution.Descriptor.Sources.Single(candidate
                => candidate.Path == binding.Descriptor.Sources[0].SourcePath);

        var values = source.GraphKey is { } key
            ? GraphRelationalProjection.Split(key, binding.Graph.Key)
            : [];

        if (values.Length != owner.GraphColumns.Count)
        {
            throw new GraphMappingException("The revision owner does not preserve the complete graph domain.");
        }

        // WHY: Use the exact captured mapped coordinate names; no table or column names are inferred from user keys.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < values.Length; index++)
        {
            _scope.Add(Property(owner.GraphColumns[index]), values[index]);
        }
    }

    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    internal async ValueTask<Guid?> ReadAsync(
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        await _session
            .RequireReadViewAsync([_table.Metadata], cancellationToken)
            .ConfigureAwait(false);

        var query = _session
            .Context
            .Set<Dictionary<string, object>>(_table.Metadata.Name)
            .AsNoTracking()
            .IgnoreQueryFilters();

        var row = Expression.Parameter(typeof(Dictionary<string, object>), "revisionOwner");
        Expression predicate = Expression.Constant(true);

        foreach (var value in _scope)
        {
            var property = GraphRelationalProjection.Property(row, value.Key);
            predicate = Expression.AndAlso(
                predicate,
                Expression.Equal(
                    property,
                    GraphRelationalProjection.Parameter(value.Value, property.Type)));
        }

        var found = await query
            .Where(Expression.Lambda<Func<Dictionary<string, object>, bool>>(predicate, row))
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        Validate(cancellationToken);

        return (Guid?)found?["Revision"];
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    internal async ValueTask<Guid> InitializeAsync(
        CancellationToken cancellationToken
    )
    {
        RequireWrite(cancellationToken);

        if (await ReadAsync(cancellationToken)
                .ConfigureAwait(false) is { } existing)
        {
            return existing;
        }

        var revision = Guid.NewGuid();
        var values = new Dictionary<IProperty, object?>(_scope) { [Property("Revision")] = revision };
        var command = Command();
        await using var commandDisposal = command.ConfigureAwait(false);
        var names = new string[values.Count];
        var parameters = new string[values.Count];
        var ordinal = 0;

        foreach (var value in values)
        {
            names[ordinal] = _table.Column(value.Key);
            parameters[ordinal] = _table.Bind(command, value.Key, value.Value);
            ordinal++;
        }

        command.CommandText = $$"""
            INSERT INTO {{_table.Address}} ({{string.Join(",", names)}}) VALUES ({{string.Join(",", parameters)}})
            """;

        if (await ExecuteAsync(command, cancellationToken)
                .ConfigureAwait(false)
            != 1)
        {
            throw Invalid("Process-index activation did not create exactly one transactional revision owner.");
        }

        return revision;
    }

    internal async ValueTask<Guid?> AdvanceAsync(
        CancellationToken cancellationToken
    )
    {
        RequireWrite(cancellationToken);
        var revision = Guid.NewGuid();
        var command = Command();
        await using var commandDisposal = command.ConfigureAwait(false);
        var parameter = _table.Bind(command, Property("Revision"), revision);
        var predicate = _table.Match(command, _scope);
        command.CommandText = $$"""
            UPDATE {{_table.Address}} SET {{_table.Column(Property("Revision"))}} = {{parameter}} WHERE {{predicate}}
            """;

        return await ExecuteAsync(command, cancellationToken)
                .ConfigureAwait(false) switch
            {
                0 => null,
                1 => revision,
                _ => throw Invalid("Process-index revision advancement affected more than its one owner."),
            };
    }

    internal async Task DropAsync(
        CancellationToken cancellationToken
    )
    {
        RequireWrite(cancellationToken);
        var command = Command();
        await using var commandDisposal = command.ConfigureAwait(false);
        var predicate = _table.Match(command, _scope);
        command.CommandText = $$"""DELETE FROM {{_table.Address}} WHERE {{predicate}}""";
        await ExecuteAsync(command, cancellationToken)
            .ConfigureAwait(false);
    }

    private DbCommand Command()
    {
        var context = _session.Context;
        var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();

        if (context.Database.GetCommandTimeout() is { } timeout)
        {
            command.CommandTimeout = timeout;
        }

        return command;
    }

    private async ValueTask<int> ExecuteAsync(
        DbCommand command,
        CancellationToken cancellationToken
    )
    {
        RequireWrite(cancellationToken);

        if (_session.Context.Database.ProviderName is "Doka.EntityFrameworkCore.MySql")
        {
            // WHY: Reuse the qualified prepared transport for GUIDs under NO_BACKSLASH_ESCAPES.
            await command
                .PrepareAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        var boundary = _session.MutationBoundary
            ?? throw Invalid("The process-index revision lost its protected mutation boundary.");

        boundary.BeforePrivateEffect();
        var result = await command
            .ExecuteNonQueryAsync(cancellationToken)
            .ConfigureAwait(false);

        Validate(cancellationToken);

        return result;
    }

    private IProperty Property(
        string name
    ) => _table.Metadata.FindProperty(name)
        ?? throw new GraphMappingException("A process-index revision coordinate is missing.");

    private void Validate(
        CancellationToken cancellationToken
    )
    {
        _binding.Validate();
        _session.Validate(_session.Execution, cancellationToken);
    }

    private void RequireWrite(
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);

        if (_session.MutationBoundary is null
            || _session.Context.Database.CurrentTransaction is null)
        {
            throw Invalid("Process-index revisions require the existing protected Host write boundary.");
        }
    }

    private static GraphQueryException Invalid(
        string message
    ) => new(GraphQueryFailureReason.InvalidRequest, message);
}
