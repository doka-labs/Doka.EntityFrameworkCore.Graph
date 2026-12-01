namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphRelationalDbMutationStore
{
    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    internal override async ValueTask<IReadOnlyDictionary<IProperty, object?>?> BindKeyAsync(
        GraphSourceDescriptor source,
        GraphKeyDescriptor key,
        GraphKeyValue canonicalValue,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        RequireSource(source);

        if (!key.CanonicalType.IsInstanceOfType(canonicalValue.UntypedValue))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "A native key binding requires its complete declared canonical value type.");
        }

        if (key.BindingKind is GraphEndpointBindingKind.PrincipalJoin)
        {
            var principal = Principal(key);
            GraphRelationalMutationRow? found = null;

            try
            {
                await foreach (var candidate in ReadRowsAsync(
                        principal,
                        principal.Key,
                        canonicalValue,
                        null,
                        cancellationToken)

                    // WHY: ReadRowsAsync already receives the same token;
                    // keep the enumeration cancellation contract explicit.
                    // ReSharper disable once RedundantWithCancellation
                    .WithCancellation(cancellationToken)
                    .ConfigureAwait(false))
                {
                    if (found is not null)
                    {
                        candidate.Dispose();

                        throw Conflict();
                    }

                    found = candidate;
                }

                if (found is null)
                {
                    return null;
                }

                var joined = new Dictionary<IProperty, object?>(key.DependentForeignKey.Count);

                for (var index = 0; index < key.DependentForeignKey.Count; index++)
                {
                    var dependent = key.DependentForeignKey[index].Metadata;
                    joined.Add(
                        dependent,
                        GraphRelationalProjection.Snapshot(
                            dependent,
                            found.Value(key.PrincipalKey[index].Metadata)));
                }

                return joined;
            }
            finally
            {
                found?.Dispose();
            }
        }

        var values = GraphRelationalProjection.Split(key, canonicalValue);
        var mapped = new Dictionary<IProperty, object?>(key.Properties.Count);

        for (var index = 0; index < key.Components.Count; index++)
        {
            var component = key.Components[index];

            if (component.Property is { } property)
            {
                mapped.Add(property.Metadata, GraphRelationalProjection.Snapshot(property.Metadata, values[index]));
            }
            else if (!await LiteralMatchesAsync(component, values[index], cancellationToken)
                .ConfigureAwait(false))
            {
                return null;
            }
        }

        return mapped;
    }

    private protected override async ValueTask<object> ReadCanonicalKeyAsync(
        GraphRelationalMutationRow row,
        GraphKeyDescriptor key,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        RequireSource(row.Source);

        if (row.TryGetKey(key, out var cached))
        {
            return cached ?? throw Invariant("A required captured canonical key cannot be null.");
        }

        var value = await ReadKeyCoreAsync(row, key, cancellationToken)
            .ConfigureAwait(false);

        return row.CaptureKey(key, value);
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private async ValueTask<object> ReadKeyCoreAsync(
        GraphRelationalMutationRow row,
        GraphKeyDescriptor key,
        CancellationToken cancellationToken
    )
    {
        if (key.BindingKind is GraphEndpointBindingKind.PrincipalJoin)
        {
            var principal = Principal(key);
            var claims = new Dictionary<IProperty, object?>(key.PrincipalKey.Count);

            for (var index = 0; index < key.PrincipalKey.Count; index++)
            {
                claims.Add(key.PrincipalKey[index].Metadata, row.Value(key.DependentForeignKey[index].Metadata));
            }

            GraphRelationalMutationRow? found = null;

            try
            {
                await foreach (var candidate in ReadRowsAsync(
                        principal,
                        null,
                        null,
                        claims,
                        cancellationToken)

                    // WHY: ReadRowsAsync already receives the same token;
                    // keep the enumeration cancellation contract explicit.
                    // ReSharper disable once RedundantWithCancellation
                    .WithCancellation(cancellationToken)
                    .ConfigureAwait(false))
                {
                    if (found is not null)
                    {
                        candidate.Dispose();

                        throw Conflict();
                    }

                    found = candidate;
                }

                if (found is null)
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.EndpointIntegrityViolation,
                        "A stored endpoint has no participating scoped native principal.");
                }

                return await ReadCanonicalKeyAsync(found, principal.Key!, cancellationToken)
                    .ConfigureAwait(false);
            }
            finally
            {
                found?.Dispose();
            }
        }

        var values = new object?[key.Components.Count];

        for (var index = 0; index < values.Length; index++)
        {
            var component = key.Components[index];
            values[index] = component.Property is { } property
                ? row.Value(property.Metadata)
                : component.Literal!.Value;
        }

        return GraphRelationalProjection.Compose(key, values);
    }

    private GraphSourceDescriptor Principal(
        GraphKeyDescriptor key
    ) => Binding.Descriptor.Sources.Single(source => source.Path == key.PrincipalSourcePath);

    private async ValueTask<GraphSourceKey> OwnerKeyAsync(
        GraphRelationalMutationRow row,
        CancellationToken cancellationToken
    )
    {
        if (GraphRelationalCanonicalIdentity.ParentKey(row.Source) is { } key)
        {
            return await ReadKeyAsync(row, key, cancellationToken)
                .ConfigureAwait(false);
        }

        var source = await ReadKeyAsync(row, row.Source.SourceKey!, cancellationToken)
            .ConfigureAwait(false);

        var target = await ReadKeyAsync(row, row.Source.TargetKey!, cancellationToken)
            .ConfigureAwait(false);

        var kind = await GraphRelationalMutationRows
            .KindAsync(this, row, cancellationToken)
            .ConfigureAwait(false);

        return GraphRelationalCanonicalIdentity.CreateSimpleKey(
            Binding.Descriptor.EdgeKeyType,
            source,
            target,
            kind);
    }

    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    private async ValueTask<bool> LiteralMatchesAsync(
        GraphKeyComponentDescriptor component,
        object? value,
        CancellationToken cancellationToken
    )
    {
        var mapping = component.NativeMapping ?? throw Invariant("A virtual key has no native comparison mapping.");
        var facts = await ReadSession
            .QualifyWorkspaceCoordinateAsync(
                Binding.Descriptor,
                component,
                cancellationToken)
            .ConfigureAwait(false);

        var command = Lease.CreateCommand(string.Empty, cancellationToken);
        await using var commandDisposal = command.ConfigureAwait(false);
        var actual = mapping.CreateParameter(command, "actual", value, false);
        var expected = mapping.CreateParameter(command, "expected", component.Literal!.Value, false);
        command.Parameters.Add(actual);
        command.Parameters.Add(expected);
        var sql = Binding.Context.GetService<ISqlGenerationHelper>();
        var collation = ReadPlatform.WorkspaceDialect.CollationSql(facts, sql);
        command.CommandText = $$"""
            SELECT CASE WHEN CAST({{sql.GenerateParameterName("expected")}} AS
            {{facts.ColumnType}}){{collation}} = {{sql.GenerateParameterName("actual")}}{{collation}}
            THEN 1
            ELSE 0 END
            """;

        var result = await command
            .ExecuteScalarAsync(cancellationToken)
            .ConfigureAwait(false);

        Validate(cancellationToken);

        return result is not null and not DBNull && Convert.ToInt64(result, CultureInfo.InvariantCulture) == 1;
    }

    private static GraphQueryException Conflict() => new(
        GraphQueryFailureReason.SourceIdentityConflict,
        "Different native rows claim one required complete canonical identity.");
}
