namespace Doka.Graph.Providers.Tests;

/// <summary>Preserves native graph-scope equality across physical and virtual canonical coordinates.</summary>
public sealed partial class ProviderVirtualGraphDomainTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderVirtualGraphDomainTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Checks exact virtual coordinates and native case aliases against every selected provider.</summary>
    public static TheoryData<string, string> Scopes
    {
        get
        {
            var data = new TheoryData<string, string>();

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                data.Add(target.Alias, "ALPHA");
                data.Add(target.Alias, "alpha");
            }

            return data;
        }
    }

    private static async Task InitializeAsync(
        DomainContext host,
        ProviderTarget target,
        CancellationToken cancellationToken
    )
    {
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await host.Database.OpenConnectionAsync(cancellationToken);
        var sql = host.GetService<ISqlGenerationHelper>();

        if (target.IsPostgres)
        {
            // WHY: The property intentionally leaves collation unknown in EF. The real schema selects
            // a collation outside search_path, so qualification must observe and quote its actual schema.
            await using var alteration = host
                .Database
                .GetDbConnection()
                .CreateCommand();

            alteration.CommandText = $$"""
                ALTER TABLE {{sql.DelimitIdentifier("DomainInstances")}}
                ALTER COLUMN {{sql.DelimitIdentifier("Family")}} TYPE text COLLATE
                {{sql.DelimitIdentifier("domain_ci", "graph_domain")}}
                """;

            await alteration.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        var family = command.CreateParameter();
        family.ParameterName = "family";
        family.Value = "Alpha";
        command.Parameters.Add(family);
        command.CommandText = $$"""
            INSERT INTO {{sql.DelimitIdentifier("DomainInstances")}}
            ({{sql.DelimitIdentifier("Family")}}, {{sql.DelimitIdentifier("Id")}})
            VALUES (@family, 7), ('Beta', 7)
            """;

        await command.ExecuteNonQueryAsync(cancellationToken);
        command.Parameters.Clear();
        command.CommandText = $$"""
            INSERT INTO {{sql.DelimitIdentifier("DomainNodes")}}
            ({{sql.DelimitIdentifier("GraphId")}}, {{sql.DelimitIdentifier("Id")}})
            VALUES (7, 1), (7, 2)
            """;

        await command.ExecuteNonQueryAsync(cancellationToken);
        command.CommandText = $$"""
            INSERT INTO {{sql.DelimitIdentifier("DomainOtherNodes")}}
            ({{sql.DelimitIdentifier("GraphId")}}, {{sql.DelimitIdentifier("Id")}})
            VALUES (7, 1), (7, 2)
            """;

        await command.ExecuteNonQueryAsync(cancellationToken);
        command.CommandText = $$"""
            INSERT INTO {{sql.DelimitIdentifier("DomainEdges")}}
            ({{sql.DelimitIdentifier("GraphId")}}, {{sql.DelimitIdentifier("FromId")}},
                {{sql.DelimitIdentifier("ToId")}})
            VALUES (7, 1, 2)
            """;

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<long> CompareAsync(
        DomainContext host,
        ProviderTarget target,
        bool qualified,
        CancellationToken cancellationToken
    )
    {
        var sql = host.GetService<ISqlGenerationHelper>();
        var collation = !qualified
            ? string.Empty
            : $$"""

            COLLATE {{
                true switch
                {
                    _ when target.IsPostgres => sql.DelimitIdentifier("domain_ci", "graph_domain"),
                    _ when target.IsSqlite => sql.DelimitIdentifier("NOCASE"),

                    // WHY: SQL Server COLLATE takes a literal name; a bracketed name is a syntax error.
                    _ => "Latin1_General_100_CI_AS",
                }
            }}
            """;

        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = $$"""
            SELECT CAST(CASE WHEN @literal{{collation}} = @scope{{collation}} THEN 1 ELSE 0
            END AS bigint)
            """;

        var literal = command.CreateParameter();
        literal.ParameterName = "literal";
        literal.Value = "ALPHA";
        command.Parameters.Add(literal);
        var scope = command.CreateParameter();
        scope.ParameterName = "scope";
        scope.Value = "alpha";
        command.Parameters.Add(scope);
        var actual = await command.ExecuteScalarAsync(cancellationToken);

        return Convert.ToInt64(actual, CultureInfo.InvariantCulture);
    }

    /// <summary>Combines a virtual family discriminator with a stored graph coordinate.</summary>
    /// <param name="Family">The native graph family coordinate.</param>
    /// <param name="Id">The physical graph identifier.</param>
    public readonly record struct DomainScope(
        string Family,
        long Id
    );

    /// <summary>Selects the public graph access contract used by this independent model.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class DomainGraph : GraphAccess<DomainScope, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class DomainInstance
    {
        public string Family { get; set; } = string.Empty;
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class DomainNode
    {
        public long GraphId { get; set; }
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class DomainOtherNode
    {
        public long GraphId { get; set; }
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class DomainEdge
    {
        public long GraphId { get; set; }
        public long FromId { get; set; }
        public long ToId { get; set; }
    }
}
