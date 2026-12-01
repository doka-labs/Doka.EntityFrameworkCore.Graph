namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Claims explicitly installed roles inside the caller's unchanged compatible host transaction.</summary>
internal sealed class MySqlGraphInstalledWorkset<TNodeKey> : MySqlGraphWorkset<TNodeKey>
    where TNodeKey : notnull
{
    private readonly string _owner;
    private bool _claimed;
    private bool _ownerReserved;
    private bool _uncertainClaim;

    private MySqlGraphInstalledWorkset(
        MySqlGraphSession session,
        GraphInstanceKey graphKey,
        Guid operationId,
        GraphWorksetIdentityLayout layout,
        bool discoveryRounds
    ) : base(
        session,
        graphKey,
        operationId,
        Address(session, session.Descriptor.Workset.VisitedEntityName),
        Address(session, session.Descriptor.Workset.CurrentEntityName),
        Address(session, session.Descriptor.Workset.NextEntityName),
        layout,
        discoveryRounds)
    {
        _owner = Address(session, session.Descriptor.Workset.OwnerEntityName);
    }

    protected override bool Temporary => false;

    internal static async ValueTask<GraphWorkset<TNodeKey>> CreateAsync(
        MySqlGraphSession session,
        GraphInstanceKey graphKey,
        CancellationToken cancellationToken,
        bool discoveryRounds = false
    )
    {
        session.Validate(cancellationToken);

        if (!session.Descriptor.Workset.IsInstalled
            || session.ReadScope.Transaction is null)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.IncompatibleReadView,
                "Installed worksets require explicit mapping and one compatible host transaction through cleanup.");
        }

        await session
            .RuntimeFacts
            .EnsureTransactionalAsync(
                session,
                session.Descriptor.Workset.NodeStorageEntities,
                cancellationToken)
            .ConfigureAwait(false);

        var layout = await MySqlGraphWorksetModelPolicy
            .ValidateInstalledSchemaAsync(session, cancellationToken)
            .ConfigureAwait(false);

        var workset = new MySqlGraphInstalledWorkset<TNodeKey>(
            session,
            graphKey,
            Guid.NewGuid(),
            layout,
            discoveryRounds);

        try
        {
            session.Execution.Retain(1);
            workset._ownerReserved = true;
            var values = workset.ScopeParameters();
            var columns = workset
                .Columns()
                .Where(name => name == "OperationId" || name.StartsWith('G'));

            var sql = $$"""
                INSERT INTO {{workset._owner}} ({{
                    string.Join(", ", columns.Select(workset.Quote))
                }}) VALUES ({{
                    string.Join(", ", values.Select(value => $$"""@{{value.Name}}"""))
                }})
                """;

            workset._uncertainClaim = true;
            await workset
                .Storage
                .ExecuteAsync(
                    sql,
                    values,

                    // WHY: The native affected-row count must match the expected effect.
                    // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
                    affected =>
                    {
                        if (affected != 1)
                        {
                            throw new InvalidOperationException(
                                "The native workset owner claim did not insert one row.");
                        }

                        workset._claimed = true;
                        workset._uncertainClaim = false;
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            session.Validate(cancellationToken);

            return workset;
        }
        catch (Exception primary)
        {
            try
            {
                await workset
                    .DisposeAsync()
                    .ConfigureAwait(false);
            }
            catch (Exception cleanup)
            {
                throw new AggregateException(primary, cleanup);
            }

            throw;
        }
    }

    protected override async Task CleanupAsync(
        CancellationToken cancellationToken
    )
    {
        List<Exception> failures = [];

        try
        {
            if (_claimed)
            {
                foreach (var table in new[] { CurrentTable, NextTable, VisitedTable, _owner }.Distinct(
                    StringComparer
                        .Ordinal))
                {
                    try
                    {
                        var removed = await CleanupCommandAsync(
                                $$"""DELETE FROM {{table}} WHERE {{ScopePredicate()}}""",
                                ScopeParameters(),
                                cancellationToken)
                            .ConfigureAwait(false);

                        if (StringComparer.Ordinal.Equals(table, _owner)
                            && removed != 1)
                        {
                            failures.Add(
                                new GraphQueryException(
                                    GraphQueryFailureReason.CleanupRequiresHostAbort,
                                    "The claimed installed operation owner changed before final cleanup."));
                        }
                    }
                    catch (Exception failure)
                    {
                        failures.Add(failure);
                    }
                }
            }

            if (_uncertainClaim)
            {
                failures.Add(
                    new GraphQueryException(
                        GraphQueryFailureReason.CleanupRequiresHostAbort,
                        "Installed operation ownership is unknown; the host must roll back this work unit."));
            }
        }
        finally
        {
            if (_ownerReserved)
            {
                Session.Execution.Release(1);
                _ownerReserved = false;
            }
        }

        if (failures.Count != 0)
        {
            throw new AggregateException(failures);
        }
    }

    private static string Address(
        MySqlGraphSession session,
        string entityName
    )
    {
        var entity = session.Descriptor.Workset.Model.FindEntityType(entityName)
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "The explicit installed workset mapping is incomplete.");

        var table = entity.GetTableName()
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "An installed workset role has no mapped physical table.");

        return session
            .Context
            .GetService<ISqlGenerationHelper>()
            .DelimitIdentifier(table, entity.GetSchema());
    }
}
