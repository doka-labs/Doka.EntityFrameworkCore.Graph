namespace Doka.Graph.Providers.Tests;

/// <summary>Checks mapped Host stamp successors independently of private Graph-generated tokens.</summary>
public sealed partial class ProviderMappedVersionTests
{
    private static readonly Guid s_replacementIncarnation = Guid.Parse("cccccccc-1111-2222-3333-444444444444");

    private readonly ProviderDatabaseFixture _fixture;

    public ProviderMappedVersionTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    private static GraphData<LabelValue> LabelData { get; } = new("mapped-version-label");

    private static async Task InitializeAsync<TGraph>(
        MappedVersionContext<TGraph> host,
        ProviderTarget target,
        CancellationToken cancellationToken
    )
        where TGraph : GraphAccess<long, long, long>, new()
    {
        await host.Database.EnsureCreatedAsync(cancellationToken);
        var instances = Quote(target, "VersionInstances");
        var nodes = Quote(target, "VersionNodes");
        var edges = Quote(target, "VersionEdges");
        var id = Quote(target, "Id");
        var graph = Quote(target, "GraphId");
        var revision = Quote(target, "Revision");
        var epoch = Quote(target, "Epoch");
        var instanceEpoch =
            host.Model.FindEntityType(typeof(VersionInstance))!.FindProperty(nameof(VersionInstance.Epoch))!;

        var edgeEpoch = host.Model.FindEntityType(typeof(VersionEdge))!.FindProperty(nameof(VersionEdge.Epoch))!;
        var parameterName = host
            .GetService<ISqlGenerationHelper>()
            .GenerateParameterName("epoch");

        await host.Database.OpenConnectionAsync(cancellationToken);

        try
        {
            await ExecuteAsync(
                $$"""
                INSERT INTO {{instances}} ({{id}}, {{revision}},
                {{epoch}})
                VALUES (1, 10, {{parameterName}})
                """,
                instanceEpoch,
                Guid.Parse("aaaaaaaa-1111-2222-3333-444444444444"),
                cancellationToken);

            await ExecuteAsync(
                $$"""INSERT INTO {{nodes}} ({{id}}, {{graph}}) VALUES (1, 1), (2, 1)""",
                null,
                null,
                cancellationToken);

            await ExecuteAsync(
                $$"""
                INSERT INTO {{edges}} ({{id}}, {{graph}},
                {{Quote(target, "Source")}}, {{Quote(target, "Target")}}, {{Quote(target, "Label")}}, {{revision}},
                {{epoch}})
                VALUES (11, 1, 1, 2, 'original', 7, {{parameterName}})
                """,
                edgeEpoch,
                Guid.Parse("bbbbbbbb-1111-2222-3333-444444444444"),
                cancellationToken);
        }
        finally
        {
            await host.Database.CloseConnectionAsync();
        }

        return;

        async Task ExecuteAsync(
            string sql,
            IProperty? guidProperty,
            Guid? value,
            CancellationToken localCancellationToken
        )
        {
            // WHY: Seed identifiers are trusted native fixture names; GUID values use the actual EF wire mapping.
            await using var command = host
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.CommandText = sql;

            if (guidProperty is not null)
            {
                command.Parameters.Add(
                    guidProperty
                        .GetRelationalTypeMapping()
                        .CreateParameter(
                            command,
                            "epoch",
                            value ?? throw new InvalidOperationException("The mapped GUID seed value is absent."),
                            false));
            }

            await command.ExecuteNonQueryAsync(localCancellationToken);
        }
    }

    private static async Task InstallTriggerAsync(
        DbContext host,
        ProviderTarget target,
        bool advanceOwner,
        bool changeIncarnation,
        CancellationToken cancellationToken,
        bool changeOwnerIncarnation = false
    )
    {
        var sql = target.IsSqlite
            ? SqliteTriggerSql(advanceOwner, changeIncarnation, changeOwnerIncarnation)
            : target.IsPostgres
                ? PostgresTriggerSql(advanceOwner, changeIncarnation, changeOwnerIncarnation)
                : SqlServerTriggerSql(advanceOwner, changeIncarnation, changeOwnerIncarnation);

        // WHY: Trigger bodies are trusted fixture DDL with native identifiers and literals, not interpolated data.
        await host.Database.OpenConnectionAsync(cancellationToken);

        try
        {
            await using var command = host
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.CommandText = sql;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        finally
        {
            await host.Database.CloseConnectionAsync();
        }
    }

    private static string SqliteTriggerSql(
        bool advanceOwner,
        bool changeIncarnation,
        bool changeOwnerIncarnation
    )
    {
        var owner = advanceOwner
            ? $$"""
            UPDATE "VersionEdges"
            SET "Revision" = OLD."Revision" + 1{{
                (changeOwnerIncarnation
                    ? $$""", "Epoch" = '{{s_replacementIncarnation:D}}'"""
                    : "")
            }}
            WHERE "Id" = NEW."Id";

            """
            : string.Empty;

        return $$"""
            CREATE TRIGGER "AdvanceGraphStamp" AFTER UPDATE OF "Label" ON "VersionEdges" BEGIN
            {{owner}}UPDATE "VersionInstances"
            SET "Revision" = "Revision" + 1{{
                (changeIncarnation
                    ? $$"""
                    , "Epoch" = '{{
                        s_replacementIncarnation
                            .ToString("D")
                            .ToUpperInvariant()
                    }}'
                    """
                    : "")
            }}
            WHERE "Id" = NEW."GraphId"; END
            """;
    }

    private static string PostgresTriggerSql(
        bool advanceOwner,
        bool changeIncarnation,
        bool changeOwnerIncarnation
    )
    {
        var owner = advanceOwner
            ? $$"""
            UPDATE "VersionEdges"
            SET "Revision" = OLD."Revision" + 1{{
                (changeOwnerIncarnation
                    ? $$""", "Epoch" = '{{s_replacementIncarnation:D}}'"""
                    : "")
            }}
            WHERE "Id" = NEW."Id";

            """
            : string.Empty;

        return $$"""
            CREATE FUNCTION "AdvanceGraphStamp"() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN
            {{owner}}UPDATE "VersionInstances"
            SET "Revision" = "Revision" + 1{{
                (changeIncarnation
                    ? $$""", "Epoch" = '{{s_replacementIncarnation:D}}'::uuid"""
                    : "")
            }}
            WHERE "Id" = NEW."GraphId"; RETURN NULL; END $$; CREATE TRIGGER "AdvanceGraphStamp"
            AFTER UPDATE OF "Label" ON "VersionEdges" FOR EACH ROW EXECUTE FUNCTION
            "AdvanceGraphStamp"()
            """;
    }

    private static string SqlServerTriggerSql(
        bool advanceOwner,
        bool changeIncarnation,
        bool changeOwnerIncarnation
    )
    {
        var owner = advanceOwner
            ? $$"""
            UPDATE e
            SET [Revision] = d.[Revision] + 1{{
                (changeOwnerIncarnation
                    ? $$""", [Epoch] = '{{s_replacementIncarnation:D}}'"""
                    : "")
            }}
            FROM [VersionEdges] e
            JOIN inserted i ON i.[Id] = e.[Id]
            JOIN deleted d ON d.[Id] = e.[Id];

            """
            : string.Empty;

        return $$"""
            CREATE TRIGGER [AdvanceGraphStamp] ON [VersionEdges] AFTER UPDATE AS BEGIN
            SET NOCOUNT ON; IF UPDATE([Label]) BEGIN {{owner}}UPDATE g
            SET [Revision] = g.[Revision] + 1{{
                (changeIncarnation
                    ? $$""", [Epoch] = '{{s_replacementIncarnation:D}}'"""
                    : "")
            }}
            FROM [VersionInstances] g
            JOIN inserted i ON i.[GraphId] = g.[Id]; END END
            """;
    }

    private static string Quote(
        ProviderTarget target,
        string name
    ) => target.IsSqlServer
        ? $$"""[{{name}}]"""
        : $$"""
        "{{name}}"
        """;

    private sealed record LabelValue(string Value);

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class InstanceGraph : GraphAccess<long, long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class OwnerGraph : GraphAccess<long, long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class VersionInstance
    {
        public long Id { get; set; }
        public long Revision { get; set; }
        public Guid Epoch { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class VersionNode
    {
        public long Id { get; set; }
        public long GraphId { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class VersionEdge
    {
        public long Id { get; set; }
        public long GraphId { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
        public string Label { get; set; } = string.Empty;
        public long Revision { get; set; }
        public Guid Epoch { get; set; }
    }
}
