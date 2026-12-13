namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalDbMutationStore : IGraphNamedEdgeTransport
{
    // WHY: Providers returning scalar affected counts need their own output envelope for NOCOUNT.
    internal bool SupportsNamedPageInsert => !_dialect.HasScalarAffectedCount;
    bool IGraphNamedEdgeTransport.ResolveStoredEndpoints => false;

    async Task IGraphNamedEdgeTransport.ReadNamedAsync(
        GraphNamedEdgeCommand statement,
        Action<DbDataReader> capture,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        RequireProtection();
        var command = Lease.CreateCommand(statement.Text, cancellationToken);
        await using var disposal = command.ConfigureAwait(false);
        BindNamed(command, statement);
        var reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        await using var readerDisposal = reader.ConfigureAwait(false);

        while (await reader
            .ReadAsync(cancellationToken)
            .ConfigureAwait(false))
        {
            Validate(cancellationToken);
            Execution.AcquireTransition();
            capture(reader);
        }

        Validate(cancellationToken);
    }

    async Task<int> IGraphNamedEdgeTransport.InsertNamedAsync(
        GraphNamedEdgeCommand statement,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        RequireProtection();

        if (!_owner._databaseImagesReady
            || !_owner._databaseImageMode)
        {
            throw Invariant("A named insertion requires the complete protected rollback image.");
        }

        var command = Lease.CreateCommand(statement.Text, cancellationToken);
        await using var disposal = command.ConfigureAwait(false);
        BindNamed(command, statement);
        await EnsureMarkerAsync(cancellationToken)
            .ConfigureAwait(false);

        _boundary.BeforeEffect();
        UnverifiedDispatch = true;
        var count = await command
            .ExecuteNonQueryAsync(cancellationToken)
            .ConfigureAwait(false);

        Validate(cancellationToken);
        UnverifiedDispatch = false;

        return count;
    }

    /// <summary>Proves the protected physical table has no undeclared effects before planning page DML.</summary>
    internal async Task<bool> AllowsIndependentEdgesAsync(
        GraphIndependentEdgePlan plan,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        RequireSource(plan.Source);
        RequireProtection();
        if (_dialect.IndependentEdgeCheck(Table(plan.Source)) is not { } check)
        {
            return false;
        }

        var command = Lease.CreateCommand(check.Sql, cancellationToken);
        await using var disposal = command.ConfigureAwait(false);
        var relation = command.CreateParameter();
        relation.ParameterName = "relation";
        relation.Value = check.Relation;
        command.Parameters.Add(relation);
        var proof = await command
            .ExecuteScalarAsync(cancellationToken)
            .ConfigureAwait(false);

        Validate(cancellationToken);

        return proof is true or 1L;
    }

    private static void BindNamed(
        DbCommand command,
        GraphNamedEdgeCommand statement
    )
    {
        foreach (var (name, property, value) in statement.Parameters)
        {
            var mapping = property.GetRelationalTypeMapping();
            command.Parameters.Add(mapping.CreateParameter(command, name, value, false));
        }
    }
}
