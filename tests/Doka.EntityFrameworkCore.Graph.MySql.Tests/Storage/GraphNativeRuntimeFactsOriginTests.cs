namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Qualifies each authoritative runtime reader independently of Host result substitution.</summary>
public sealed partial class GraphNativeRuntimeFactsOriginTests
{
    private const string CatalogSql = """
        SELECT TABLE_NAME
        FROM information_schema.TABLES
        WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = @catalogTable
        """;

    private readonly GraphDatabaseFixture _fixture;

    public GraphNativeRuntimeFactsOriginTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets all selected native readers with suppression, SQL rewriting and genuine wrapping.</summary>
    public static TheoryData<string, string, string> Profiles
    {
        get
        {
            var result = new TheoryData<string, string, string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                foreach (var reader in new[] { "runtime", "state", "engine" })
                {
                    foreach (var mode in new[] { "suppress", "rewrite", "wrap" })
                    {
                        result.Add(targets[index].Alias, reader, mode);
                    }
                }
            }

            return result;
        }
    }

    /// <summary>Gets actual final creation and execution mutations of every sealed native parameter facet.</summary>
    public static TheoryData<string, string, string> ParameterProfiles
    {
        get
        {
            var result = new TheoryData<string, string, string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                foreach (var stage in new[] { "initialized", "executing" })
                {
                    foreach (var facet in new[]
                        {
                            "count",
                            "name",
                            "db-type",
                            "native-type",
                            "direction",
                            "size",
                            "precision",
                            "scale",
                            "nullability",
                        })
                    {
                        result.Add(targets[index].Alias, stage, facet);
                    }
                }
            }

            return result;
        }
    }

    private static DataTable Synthetic(
        string reader,
        string database
    )
    {
        var result = new DataTable();

        if (reader == "runtime")
        {
            result.Columns.Add("Version", typeof(string));
            result.Columns.Add("Database", typeof(string));
            result.Columns.Add("PageSize", typeof(long));
            result.Rows.Add("99.0-MariaDB", database, 16384L);
        }
        else if (reader == "state")
        {
            result.Columns.Add("Active", typeof(bool));
            result.Columns.Add("Database", typeof(string));
            result.Rows.Add(true, database);
        }
        else
        {
            result.Columns.Add("Ordinal", typeof(int));
            result.Columns.Add("Engine", typeof(string));
            result.Rows.Add(0, "InnoDB");
        }

        return result;
    }

    private sealed class ConversionCounter
    {
        internal int Calls { get; private set; }

        internal string Convert(
            string value
        )
        {
            Calls++;

            return value == "source-table"
                ? "NativeGraphs"
                : throw new InvalidOperationException("The actual catalog converter received another model value.");
        }
    }
}
