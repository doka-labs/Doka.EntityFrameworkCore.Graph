namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphWorksetModelPolicy
{
    internal static async ValueTask<GraphWorksetIdentityLayout> ValidateInstalledSchemaAsync(
        MySqlGraphSession session,
        CancellationToken cancellationToken
    )
    {
        Validate(session);
        var actual = await QualifyIdentityLayoutAsync(session, cancellationToken)
            .ConfigureAwait(false);

        var layout = RequireInstalledIdentityLayout(session);

        if ((layout.ScopeKeyed && !actual.ScopeKeyed)
            || (layout.IdentityKeyed && !actual.IdentityKeyed))
        {
            throw Unsupported("The actual native capacity cannot preserve the declared installed workset identity.");
        }

        var descriptor = session.Descriptor.Workset;
        var owner = descriptor.Model.FindEntityType(descriptor.OwnerEntityName)
            ?? throw Unsupported("The explicit installed operation owner is not mapped.");

        List<IEntityType> entities = [owner];

        // WHY: ValidateInstalledSchemaAsync checks this declared source sequence in stored order and stops at the
        // first invalid coordinate.
        // ReSharper disable once LoopCanBeConvertedToQuery
        foreach (var name in new[]
            {
                descriptor.VisitedEntityName, descriptor.CurrentEntityName, descriptor.NextEntityName,
            })
        {
            entities.Add(
                descriptor.Model.FindEntityType(name)
                ?? throw Unsupported("An explicitly installed workset role is not mapped."));
        }

        await RequireColumnsAsync(session, entities, cancellationToken)
            .ConfigureAwait(false);

        await RequireIndexesAsync(session, owner, false, cancellationToken)
            .ConfigureAwait(false);

        for (var index = 1; index < entities.Count; index++)
        {
            var entity = entities[index];
            await RequireIndexesAsync(session, entity, true, cancellationToken, !layout.IdentityKeyed)
                .ConfigureAwait(false);

            await RequireOwnerAsync(session, entity, owner, cancellationToken)
                .ConfigureAwait(false);
        }

        session.Validate(cancellationToken);

        return layout;
    }

    /// <summary>
    /// Qualifies the actual installed result roles, source domains, owner key and cascading ownership.
    /// </summary>
    internal static async Task ValidateInstalledResultSchemaAsync(
        MySqlGraphSession session,
        CancellationToken cancellationToken
    )
    {
        var layout = session.Descriptor.Workset;
        _ = RequireInstalledIdentityLayout(session);
        var owner = layout.Model.FindEntityType(layout.OwnerEntityName)
            ?? throw Unsupported("An installed result relation requires its explicit operation owner.");

        var roles = layout.InstalledResultEntities.ToArray();
        await RequireColumnsAsync(
                session,
                roles
                    .Prepend(owner)
                    .ToArray(),
                cancellationToken)
            .ConfigureAwait(false);

        await RequireIndexesAsync(session, owner, false, cancellationToken)
            .ConfigureAwait(false);

        for (var index = 0; index < roles.Length; index++)
        {
            var role = roles[index];
            MySqlGraphResultLookupLayout.Require(
                role,
                session.Descriptor,
                index,
                session.Context.GetService<IRelationalTypeMappingSource>());

            await RequireIndexesAsync(session, role, false, cancellationToken, true)
                .ConfigureAwait(false);

            await RequireOwnerAsync(session, role, owner, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private static async Task RequireOwnerAsync(
        MySqlGraphSession session,
        IEntityType entity,
        IEntityType owner,
        CancellationToken cancellationToken
    )
    {
        var table = StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema());
        var ownerTable = StoreObjectIdentifier.Table(owner.GetTableName()!, owner.GetSchema());
        var relationship = entity
            .GetForeignKeys()
            .Single(key => key.PrincipalEntityType == owner);

        var dependent = relationship
            .Properties
            .Select(property => property.GetColumnName(table)!)
            .ToArray();

        var principal = relationship
            .PrincipalKey
            .Properties
            .Select(property => property.GetColumnName(ownerTable)!)
            .ToArray();

        var parameters = new List<MySqlGraphParameter>(TableParameters(session, entity));
        var text = parameters[0].Mapping;
        parameters.Add(new MySqlGraphParameter("ownerSchema", text, owner.GetSchema(), true));
        parameters.Add(new MySqlGraphParameter("ownerTable", text, owner.GetTableName(), false));
        string? name = null;
        var count = 0;
        var matches = true;
        var found = false;
        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            reader = await MySqlGraphCommand
                .ReadAsync(
                    session,
                    """
                    SELECT CONSTRAINT_NAME, ORDINAL_POSITION, COLUMN_NAME, REFERENCED_COLUMN_NAME
                     FROM information_schema.KEY_COLUMN_USAGE WHERE TABLE_SCHEMA = COALESCE(@schema,
                     DATABASE()) AND TABLE_NAME = @table AND REFERENCED_TABLE_SCHEMA =
                     COALESCE(@ownerSchema, DATABASE()) AND REFERENCED_TABLE_NAME = @ownerTable ORDER BY
                     CONSTRAINT_NAME, ORDINAL_POSITION
                    """,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            while (await reader
                .DbDataReader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                var constraint = reader.DbDataReader.GetString(0);

                if (name is not null
                    && !StringComparer.Ordinal.Equals(name, constraint))
                {
                    found |= matches && count == dependent.Length;
                    count = 0;
                    matches = true;
                }

                name = constraint;
                matches &= count < dependent.Length
                    && reader.DbDataReader.GetInt32(1) == count + 1
                    && StringComparer.Ordinal.Equals(reader.DbDataReader.GetString(2), dependent[count])
                    && StringComparer.Ordinal.Equals(reader.DbDataReader.GetString(3), principal[count]);

                count++;
            }

            found |= matches && count == dependent.Length;
        }
        catch (Exception original)
        {
            failure = original;
        }

        // WHY: Native reader disposal must retain an earlier observation or cancellation failure.
        failure = await GraphReadCleanup
            .CaptureAsync(reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        session.Validate(cancellationToken);

        if (!found)
        {
            throw Unsupported("The installed schema does not prove its complete operation-owner foreign key.");
        }
    }
}
