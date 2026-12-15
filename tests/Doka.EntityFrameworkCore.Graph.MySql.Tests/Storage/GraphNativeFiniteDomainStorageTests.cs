namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Retains exact original finite bytes with bounded ownership independently of UTF8 labels.</summary>
public sealed class GraphNativeFiniteDomainStorageTests
{
    private static readonly string[] s_expectedStringAu00E9Z = ["a", "\u00e9", "z"];
    private readonly GraphDatabaseFixture _fixture;

    public GraphNativeFiniteDomainStorageTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Contrasts genuine single-byte native labels with UTF8 and an insufficient storage budget.</summary>
    public static TheoryData<string, string, string> Profiles
    {
        get
        {
            var cases = new TheoryData<string, string, string>();
            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var charset in new[] { "latin1", "utf8mb4" })
                {
                    cases.Add(target.Alias, charset, "success");
                    cases.Add(target.Alias, charset, "budget");
                }
            }

            return cases;
        }
    }

    /// <summary>Requires fresh native bytes, exact additional retention and balanced failure or disposal.</summary>
    [Theory]
    [MemberData(nameof(Profiles))]
    public async Task AcquireAsync_ProtectedFiniteNativeBytes_HaveIndependentEncodingAndOwnedBudget(
        string target,
        string charset,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, charset),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(FiniteGraph));
        var source = Assert.Single(binding.Descriptor.Sources);
        var property = source.Metadata.FindProperty(nameof(FiniteRow.Value))!;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        IReadOnlyList<string>? nativeHex = null;
        Exception? failure;
        using var observed = database.Probe.Observe();

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            source.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken))
        {
            var before = execution.RetainedRecords!.Value;
            var filler = mode is "budget"
                ? checked(64L - before - 5)
                : 0;

            execution.Retain(filler);
            try
            {
                failure = await Record.ExceptionAsync(async () =>
                {
                    using var loan = frame.BeginNativeScalarObservation(cancellationToken);
                    using var columns = await MySqlGraphNativeColumnFacts.ReadProtectedAsync(
                        frame,
                        loan,
                        binding,
                        source,
                        range.RequireLocator(frame, source.Metadata),
                        [property],
                        cancellationToken);

                    var column = columns.RequireSource(frame, binding.Descriptor, source, property);
                    Assert.Equal(s_expectedStringAu00E9Z, column.FiniteMembers);
                    nativeHex = Assert.IsType<IReadOnlyList<string>>(column.NativeFiniteMemberHex, exactMatch: false);
                    Assert.Equal(ExpectedNativeHex(charset), nativeHex);

                    Assert.Equal(charset, column.CharacterSet);
                    Assert.Equal(before + 6, execution.RetainedRecords);
                });

                Assert.Equal(before + filler, execution.RetainedRecords);
            }
            finally
            {
                execution.Release(filler);
            }
        }

        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, cancellationToken);
        }

        // Assert
        AssertFiniteObservation(mode, failure, nativeHex, database.Probe.Commands);

        Assert.All(database.Probe.Commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    private static string[] ExpectedNativeHex(
        string charset
    ) =>
    [
        "61",
        charset is "latin1"
            ? "E9"
            : "C3A9",
        "7A",
    ];

    private static void AssertFiniteObservation(
        string mode,
        Exception? failure,
        IReadOnlyList<string>? nativeHex,
        IReadOnlyList<NativeCommandObservation> commands
    )
    {
        if (mode is "budget")
        {
            Assert.IsType<GraphBudgetExceededException>(failure);
            Assert.Null(nativeHex);
            Assert.DoesNotContain(commands, command => IsFiniteObservation(command.Sql));
        }
        else
        {
            Assert.Null(failure);
            Assert.NotNull(nativeHex);
            Assert.Throws<ObjectDisposedException>(() => _ = nativeHex[0]);
            Assert.Single(commands, command => IsFiniteObservation(command.Sql));
        }
    }

    private static bool IsFiniteObservation(
        string sql
    ) => sql.StartsWith("BEGIN NOT ATOMIC DECLARE v TYPE OF ", StringComparison.Ordinal)
        || sql.StartsWith("SELECT `n`,CAST(`v` ^ 0 AS UNSIGNED),", StringComparison.Ordinal);

    private static void Configure(
        ModelBuilder model,
        string charset
    )
    {
        model
            .HasCharSet(charset)
            .UseCollation($$"""{{charset}}_bin""");

        model
            .Entity<FiniteRow>()
            .ToTable("FiniteStorageRows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<FiniteRow>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<FiniteRow>()
            .Property(row => row.Value)
            .HasColumnType("enum('a','\u00e9','z')")
            .IsRequired();

        model.HasGraph<FiniteGraph>(graph =>
        {
            graph
                .HasIdentity("finite.native.storage")
                .IsDirected()
                .FixedInstance(7L);

            graph.HostNodes<FiniteRow>(source => source.HasNodeKey(row => row.Value));
        });
    }

    /// <summary>Declares one actual finite source domain and its ordinary graph key.</summary>
    public sealed class FiniteGraph : GraphAccess<long, string>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class FiniteRow : INativeHostEntity
    {
        public long Id { get; set; }
        public string Value { get; set; } = string.Empty;
    }
}
