namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalDbMutationStore
{
    private async ValueTask PrepareImageScopeAsync(
        DatabaseImage image,
        CancellationToken cancellationToken
    )
    {
        await EnsureNativeDomainsAsync(image.Scope.Source, cancellationToken)
            .ConfigureAwait(false);

        var source = image.Scope.Source;
        var opaque = Binding.Descriptor.Sources.Any(candidate => ReferenceEquals(candidate, source))
            && GraphSourceScope.RequiresOwnerImage(Binding.Descriptor, source);

        if (!opaque)
        {
            var root = DatabaseImageRoot(source);
            image.Root = image.Scope.Predicates is null
                ? root
                : Where(root, image.Scope.Predicates);

            return;
        }

        var ownerKey = GraphSourceScope.OwnerRole(source)
            .KeyBinding!;

        var properties = (ownerKey.BindingKind is GraphEndpointBindingKind.PrincipalJoin
                ? ownerKey.DependentForeignKey
                : ownerKey.Properties)
            .Select(property => property.Metadata)
            .ToArray();

        image.OwnerProperties = properties;
        var sql = Binding.Context.GetService<ISqlGenerationHelper>();
        var declarations = new string[Math.Max(1, properties.Length)];
        image.OwnerTable = sql.DelimitIdentifier(
            ReadPlatform.WorkspaceDialect.TemporaryName(
                "dg_owners_"
                + Guid
                    .NewGuid()
                    .ToString("N")));

        if (properties.Length == 0)
        {
            declarations[0] = $$"""{{sql.DelimitIdentifier("present")}} int NOT NULL""";
        }
        else
        {
            for (var index = 0; index < properties.Length; index++)
            {
                var facts = await _session
                    .CapturePhysicalCoordinateAsync(
                        Binding.Descriptor,
                        properties[index],
                        cancellationToken)
                    .ConfigureAwait(false);

                declarations[index] = $$"""
                    {{OwnerColumn(index)}} {{_dialect.ImageColumnType(facts.Value)}}{{
                        ReadPlatform.WorkspaceDialect.CollationSql(facts.Value, sql)
                    }} NULL
                    """;
            }
        }

        await CreateImageObjectAsync(
                ReadPlatform.WorkspaceDialect.CreateTemporaryTableSql(
                    image.OwnerTable,
                    string.Join(", ", declarations)),
                () => image.OwnerCreated = true,
                cancellationToken)
            .ConfigureAwait(false);

        if (properties.Length != 0)
        {
            await CommandAsync(
                    $$"""
                    CREATE INDEX
                    {{sql.DelimitIdentifier("dg_owner_pk_" + Guid.NewGuid().ToString("N"))}}
                    ON {{image.OwnerTable}}
                    ({{string.Join(", ", Enumerable.Range(0, properties.Length).Select(OwnerColumn))}})
                    """,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        var parent = GraphSourceScope
            .Resolve(Binding.Descriptor, source)[1];

        // WHY: Opaque owner codecs have no SQL inverse. Freeze their actual dependent coordinates
        // in native storage before effects; cleanup then needs no client graph or expired search budget.
        await foreach (var root in DatabaseImageRootsAsync(new DatabaseImageScope(parent, null), cancellationToken)

            // WHY: DatabaseImageRootsAsync already receives the same token;
            // keep the enumeration cancellation contract explicit.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            await foreach (var row in ReadRootAsync(parent, root, cancellationToken)

                // WHY: ReadRootAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                using var owner = row;
                var key = await OwnerKeyAsync(owner, cancellationToken)
                    .ConfigureAwait(false);

                await AppendImageOwnerAsync(image, ownerKey, key, cancellationToken)
                    .ConfigureAwait(false);

                if (!Binding.Descriptor.IsMultigraph
                    && parent.Kind is GraphSourceKind.Edge)
                {
                    var parts = GraphRelationalCanonicalIdentity.ReadSimpleKey(key);

                    if (parts.Kind is EdgeKind.Undirected)
                    {
                        var reversed = GraphRelationalCanonicalIdentity.CreateSimpleKey(
                            ownerKey.CanonicalType,
                            parts.Second,
                            parts.First,
                            parts.Kind);

                        await AppendImageOwnerAsync(image, ownerKey, reversed, cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
            }
        }
    }

    private async ValueTask AppendImageOwnerAsync(
        DatabaseImage image,
        GraphKeyDescriptor ownerKey,
        GraphSourceKey key,
        CancellationToken cancellationToken
    )
    {
        var claims = await BindKeyAsync(image.Scope.Source, ownerKey, key, cancellationToken)
            .ConfigureAwait(false);

        if (claims is null)
        {
            return;
        }

        var properties = image.OwnerProperties
            ?? throw Invariant("An opaque database scope omitted its native owner coordinates.");

        var command = Lease.CreateCommand(string.Empty, cancellationToken);
        await using var commandDisposal = command.ConfigureAwait(false);
        var table = Table(image.Scope.Source);
        var slots = new string[properties.Count];

        for (var index = 0; index < properties.Count; index++)
        {
            slots[index] = table.Bind(command, properties[index], claims[properties[index]]);
        }

        command.CommandText = $$"""
            INSERT INTO {{image.OwnerTable}}{{
                (properties.Count == 0
                    ? " VALUES (1)"
                    : $$"""
                     ({{
                         string.Join(
                             ", ",
                             Enumerable
                                 .Range(0, properties.Count)
                                 .Select(OwnerColumn))
                     }}) VALUES ({{string.Join(", ", slots)}})
                    """)
            }}
            """;

        await command
            .ExecuteNonQueryAsync(cancellationToken)
            .ConfigureAwait(false);

        Validate(cancellationToken);
    }

    private async ValueTask FillOwnedDatabaseImageAsync(
        DatabaseImage image,
        string destination,
        bool cleanup,
        CancellationToken cancellationToken
    )
    {
        var table = Table(image.Scope.Source);
        var properties = image.OwnerProperties
            ?? throw Invariant("An opaque database image lost its frozen owner relation.");

        var matches = new string[properties.Count];

        for (var index = 0; index < properties.Count; index++)
        {
            // WHY: The physical source column supplies native equality; the frozen scalar is never
            // interpreted by a CLR alias comparer or decoded from an opaque owner string.
            matches[index] = $$"""
                {{table.Column(properties[index])}} = owner_image.{{OwnerColumn(index)}}
                """;
        }

        var sql = $$"""
            INSERT INTO {{destination}} ({{string.Join(", ", image.Columns)}}) SELECT
            {{string.Join(", ", image.Properties.Select(property => table.Column(property)))}}
            FROM {{table.Address}}
            WHERE EXISTS (SELECT 1
            FROM {{image.OwnerTable}} owner_image{{
                (matches.Length == 0
                    ? string.Empty
                    : $$""" WHERE {{string.Join(" AND ", matches)}}""")
            }})
            """;

        if (cleanup)
        {
            await CleanupCommandAsync(sql, cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            await CommandAsync(sql, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private string OwnerColumn(
        int index
    ) => Binding
        .Context
        .GetService<ISqlGenerationHelper>()
        .DelimitIdentifier("owner" + index.ToString(CultureInfo.InvariantCulture));
}
