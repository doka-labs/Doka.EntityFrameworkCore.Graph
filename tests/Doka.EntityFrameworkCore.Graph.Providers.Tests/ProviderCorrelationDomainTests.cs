namespace Doka.Graph.Providers.Tests;

/// <summary>Separates exact private correlation transport from ordinary Host decimal facets.</summary>
public sealed class ProviderCorrelationDomainTests
{
    private readonly ProviderDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public ProviderCorrelationDomainTests(
        ProviderDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Gets every selected transport, including the explicit SQL Server negative boundary.</summary>
    public static TheoryData<string, bool> NativeCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Reports the SQL Server decimal correlation boundary before native work or source enumeration.</summary>
    [Fact]
    public void InspectReferencesSupport_SqlServer_ReportsCompleteDecimalCorrelationAsUnsupportedOffline()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<ProviderContext>().UseSqlServer(
                "Server=127.0.0.1;Database=unopened;User Id=unused;Password=unused;Encrypt=false",
                native => native.UseGraphs())
            .Options;

        using var host = new ProviderContext(options);
        var writer = ProviderSeed.Writer(host);
        var decimals = writer.CreateCorrelatedEdges(
            new[] { new CorrelatedEdgeInput<EdgeInput<long>, decimal>(decimal.MaxValue, new EdgeInput<long>(1, 2)) });

        var strings = writer.CreateCorrelatedEdges(
            new[] { new CorrelatedEdgeInput<EdgeInput<long>, string>("exact", new EdgeInput<long>(1, 2)) });

        // Act
        var unsupported = decimals.InspectReferencesSupport();
        var ordinary = decimals.InspectSupport();
        var otherCorrelation = strings.InspectReferencesSupport();
        var property = host.Model.FindEntityType(typeof(ProviderEdge))!.FindProperty(nameof(ProviderEdge.Fare))!;

        // Assert
        Assert.Equal(GraphSupportStatus.Unsupported, unsupported.Status);
        Assert.Contains(
            unsupported.Requirements,
            requirement => requirement.Code == "ExactNativeCorrelationDomainRequired");

        Assert.NotEqual(GraphSupportStatus.Unsupported, ordinary.Status);
        Assert.NotEqual(GraphSupportStatus.Unsupported, otherCorrelation.Status);
        Assert.Equal("decimal(18,2)", property.GetColumnType());
        Assert.Equal(
            ConnectionState.Closed,
            host.Database.GetDbConnection()
                .State);
    }

    /// <summary>Returns every CLR decimal value without rounding to a provider's Host default precision.</summary>
    [Theory]
    [MemberData(nameof(NativeCases))]
    public async Task ExecuteWithReferencesAsync_NativeCorrelation_RoundtripsExtremesAndMixedScales(
        string target,
        bool staged
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        const decimal tiny = 0.0000000000000000000000000001m;
        decimal[] values =
        [
            decimal.MinValue, decimal.MaxValue, tiny, 0m, 123.456789m,
            0.1234567890123456789012345678m,
        ];

        var options = CaptureOptions(staged);
        var rows = values.Select(value => new CorrelatedEdgeInput<EdgeInput<long>, decimal>(
            value,
            new EdgeInput<long>(1, 2)));

        var operation = ProviderSeed
            .Scope(host)
            .WithQueryOptions(options)
            .Mutations()
            .CreateCorrelatedEdges(rows);

        List<decimal> captured = [];
        var selected = 0L;
        List<NativeDecimalControl> controls = [];

        if (database.Target.IsPostgres)
        {
            foreach (var domain in new[] { "parameter", "numeric", "numeric(57,28)" })
            {
                foreach (var value in new[] { decimal.MaxValue, tiny })
                {
                    controls.Add(await ReadNativeControlAsync(host, domain, value, cancellationToken));
                }
            }
        }

        // Act
        var failure = await Record.ExceptionAsync(() => operation.ExecuteWithReferencesAsync(
            async (references, callbackCancellationToken) =>
            {
                captured = await references
                    .Select(row => row.Correlation)
                    .ToListAsync(callbackCancellationToken);

                selected = await references
                    .Where(row => row.Correlation == tiny)
                    .LongCountAsync(callbackCancellationToken);
            },
            cancellationToken));

        var stored = await host
            .Edges
            .AsNoTracking()
            .LongCountAsync(cancellationToken);

        if (database.Target.IsPostgres)
        {
            WriteNativeControls(target, staged, controls);
        }

        // Assert
        if (database.Target.IsSqlServer)
        {
            Assert.Equal(
                GraphQueryFailureReason.UnsupportedCombination,
                Assert.IsType<GraphQueryException>(failure)
                    .Reason);

            Assert.Empty(captured);
            Assert.Equal(0L, stored);
        }
        else
        {
            Assert.Null(failure);
            Assert.Equal(values.Order(), captured.Order());
            Assert.Equal(1L, selected);
            Assert.Equal(values.Length, stored);
        }

        Assert.Same(transaction, host.Database.CurrentTransaction);

        if (database.Target.IsPostgres)
        {
            AssertNativeDecimalControls(controls, tiny);
        }
    }

    private static GraphQueryOptions CaptureOptions(
        bool staged
    ) => new()
    {
        Algorithms = new GraphAlgorithmOptions
        {
            MutationComparison = new GraphMutationComparisonOptions
            {
                InputCapture = staged
                    ? GraphInputCaptureStrategy.DatabaseStaging
                    : GraphInputCaptureStrategy.AdaptiveDirect,
            },
        },
    };

    private void WriteNativeControls(
        string target,
        bool staged,
        List<NativeDecimalControl> controls
    ) => _output.WriteLine(
        "POSTGRES_DECIMAL_CONTROL "
        + JsonSerializer.Serialize(
            new
            {
                target,
                staged,
                controls,
            }));

    private static void AssertNativeDecimalControls(
        List<NativeDecimalControl> controls,
        decimal tiny
    )
    {
        Assert.All(
            controls.Where(control => control.Domain != "numeric(57,28)" || control.Input == tiny),
            control =>
            {
                Assert.Null(control.Failure);
                Assert.Equal(control.Input, control.Actual);
            });

        var fixedExtreme = Assert.Single(
            controls,
            control => control is { Domain: "numeric(57,28)", Input: decimal.MaxValue });

        // WHY: The fixed-domain control diagnoses provider decoding; improved decoding must
        // remain welcome. Graph correctness requires the uncoerced native domain to be exact.
        if (fixedExtreme.Failure is null)
        {
            Assert.Equal(fixedExtreme.Input, fixedExtreme.Actual);
        }
    }

    /// <summary>Reads an ordinary native parameter without involving any Graph stage or reader.</summary>
    private static async Task<NativeDecimalControl> ReadNativeControlAsync(
        DbContext host,
        string domain,
        decimal value,
        CancellationToken cancellationToken
    )
    {
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = domain == "parameter"
            ? "SELECT @value"
            : $$"""SELECT CAST(@value AS {{domain}})""";

        var parameter = command.CreateParameter();
        parameter.ParameterName = "value";
        parameter.DbType = DbType.Decimal;
        parameter.Value = value;
        command.Parameters.Add(parameter);

        try
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new InvalidOperationException("The independent native decimal control returned no row.");
            }

            return new NativeDecimalControl(domain, value, reader.GetDecimal(0), null, null);
        }
        catch (Exception failure)
        {
            return new NativeDecimalControl(
                domain,
                value,
                null,
                failure.GetType()
                    .FullName,
                failure.ToString());
        }
    }

    // WHY: System.Text.Json reads these properties for the diagnostic report.
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed record NativeDecimalControl(
        string Domain,
        decimal Input,
        decimal? Actual,
        string? FailureType,
        string? Failure
    );
}
