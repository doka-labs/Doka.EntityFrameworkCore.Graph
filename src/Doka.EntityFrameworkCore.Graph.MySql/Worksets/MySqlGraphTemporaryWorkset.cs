namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Owns uniquely created InnoDB temporary roles on the already pinned physical host session.</summary>
internal sealed class MySqlGraphTemporaryWorkset<TNodeKey> : MySqlGraphWorkset<TNodeKey>
    where TNodeKey : notnull
{
    private readonly MySqlGraphTemporaryWorkspace _workspace;

    private MySqlGraphTemporaryWorkset(
        MySqlGraphSession session,
        GraphInstanceKey graphKey,
        Guid operationId,
        GraphWorksetIdentityLayout layout,
        bool discoveryRounds
    ) : base(
        session,
        graphKey,
        operationId,
        Address(session, "v"),
        Address(session, "c"),
        Address(session, "n"),
        layout,
        discoveryRounds)
    {
        _workspace = new MySqlGraphTemporaryWorkspace(Storage);
    }

    protected override bool Temporary => true;

    internal static async ValueTask<GraphWorkset<TNodeKey>> CreateAsync(
        MySqlGraphSession session,
        GraphInstanceKey graphKey,
        CancellationToken cancellationToken,
        bool discoveryRounds = false
    )
    {
        session.Validate(cancellationToken);

        if (session.ReadScope.Transaction is null)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.IncompatibleReadView,
                "Temporary graph worksets require the same compatible host transaction through cleanup.");
        }

        var layout = await MySqlGraphWorksetModelPolicy
            .QualifyIdentityLayoutAsync(session, cancellationToken)
            .ConfigureAwait(false);

        var workset = new MySqlGraphTemporaryWorkset<TNodeKey>(
            session,
            graphKey,
            Guid.NewGuid(),
            layout,
            discoveryRounds);

        try
        {
            foreach (var role in discoveryRounds
                ? new[] { "v" }
                : new[] { "v", "c", "n" })
            {
                await workset
                    ._workspace
                    .CreateRoleAsync(role, workset.CreateColumns(), cancellationToken)
                    .ConfigureAwait(false);

                session.Validate(cancellationToken);
            }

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

    protected override Task CleanupAsync(
        CancellationToken cancellationToken
    ) => _workspace.CleanupAsync(cancellationToken);

    private string CreateColumns()
    {
        var model = Session.Descriptor.Workset.Model.FindEntityType(Session.Descriptor.Workset.NodeEntityName)!;
        var columns = new List<string>
        {
            $$"""
            {{Quote("OperationId")}} {{
                model.FindProperty("OperationId")!.GetRelationalTypeMapping()
                    .StoreType
            }} NOT NULL
            """,
            $$"""
            {{Quote("Sequence")}} {{
                model.FindProperty("Sequence")!.GetRelationalTypeMapping()
                    .StoreType
            }} NOT NULL
            """,
        };

        AppendColumns(columns, "G", MySqlGraphWorksetModelPolicy.GraphKey(Session.Descriptor));
        AppendColumns(columns, "K", Key);
        var scope = Columns()
            .Where(name => name == "OperationId" || (Layout.ScopeKeyed && name.StartsWith('G')))
            .ToArray();

        var identity = IdentityKeyed
            ? Columns()
                .Where(name => name != "Sequence")
            : scope.Append("Sequence");

        columns.Add($$"""PRIMARY KEY ({{string.Join(", ", identity.Select(Quote))}})""");

        if (IdentityKeyed)
        {
            columns.Add(
                $$"""
                UNIQUE KEY {{Quote("Sequence")}} ({{
                    string.Join(
                        ", ",
                        scope
                            .Append("Sequence")
                            .Select(Quote))
                }})
                """);
        }

        return string.Join(", ", columns);
    }

    private void AppendColumns(
        List<string> columns,
        string prefix,
        GraphKeyDescriptor? key
    )
    {
        if (key is null)
        {
            return;
        }

        for (var index = 0; index < key.Components.Count; index++)
        {
            var facts = MySqlGraphWorksetModelPolicy.Native(key.Components[index]);
            var column = $$"""
                {{
                    Quote(prefix + index.ToString(CultureInfo.InvariantCulture))
                }} {{facts.ColumnType}}
                """;

            if (facts.Collation is { } collation)
            {
                column += $$""" COLLATE {{Quote(collation)}}""";
            }
            else if (facts.CharacterSet is { } charset)
            {
                // WHY: A configured collation selects its charset; this fact is only an inherited default.
                column += $$""" CHARACTER SET {{Quote(charset.Value)}}""";
            }

            columns.Add($$"""{{column}} NOT NULL""");
        }
    }

    private static string Address(
        MySqlGraphSession session,
        string role
    ) => MySqlGraphTemporaryWorkspace.RoleAddress(MySqlGraphWorksetContext.ForQuery(session), role);
}
