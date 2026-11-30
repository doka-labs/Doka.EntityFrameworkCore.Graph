namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Retains the actual opaque encoder input and native facets without granting row participation.</summary>
public sealed class GraphOwnerImageInputTests
{
    // WHY: The static model callback that reads this probe is shared by every test in the process and receives no test
    // context; AsyncLocal scopes the probe to the current test's asynchronous flow.
    private static readonly AsyncLocal<EncodingCalls?> s_calls = new();
    private readonly GraphDatabaseFixture _servers;

    public GraphOwnerImageInputTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }

    /// <summary>Exercises both native text and binary encoder outputs on every selected server.</summary>
    public static TheoryData<string, bool> Cases
    {
        get
        {
            var result = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias, false);
                result.Add(target.Alias, true);
            }

            return result;
        }
    }

    /// <summary>Replays native inputs without encoder reentry and rejects foreign or dead owners.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Bind_InputCapsule_BindsTheActualOwnerMappingOnce(
        string target,
        bool binary
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => Configure(model, binary),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(InputGraph));
        var source = binding.Descriptor.Sources.Single(item => item.Metadata.ClrType == typeof(InputWindow));
        var role = GraphSourceScope.OwnerRole(source);
        var keyBinding = role.KeyBinding ?? throw new InvalidOperationException("The owner role has no key.");
        var key = GraphRelationalCanonicalIdentity.CreateSimpleKey(
            keyBinding.CanonicalType,
            1L,
            2L,
            EdgeKind.Undirected);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 512 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var calls = new EncodingCalls();
        s_calls.Value = calls;
        var retained = execution.RetainedRecords;
        using var observed = database.Probe.Observe();

        try
        {
            // Act
            using var input = MySqlGraphOwnerImageInput.Bind(frame, binding, source, role, key, cancellationToken);
            Assert.Equal(1, calls.Count);
            Assert.Same(keyBinding.Components[0].Property!.Metadata, input.Property);
            var first = input.CreateParameter("firstInput");
            var expectedText = string.Create(CultureInfo.InvariantCulture, $"1:2:{(int)EdgeKind.Undirected}");
            var expected = binary
                ? Encoding.UTF8.GetBytes(expectedText)
                : (object)expectedText;

            Assert.Equal(expected, first.Value);
            var facets = (first.MySqlDbType, first.Size, first.Precision, first.Scale, first.IsNullable);
            if (first.Value is byte[] bytes)
            {
                bytes[0] = 0;
            }
            else
            {
                first.Value = "poison";
            }

            var second = input.CreateParameter("secondInput");
            Assert.Equal(
                binary
                    ? Encoding.UTF8.GetBytes(expectedText)
                    : expectedText,
                second.Value);

            Assert.Equal(facets, (second.MySqlDbType, second.Size, second.Precision, second.Scale, second.IsNullable));
            await using var command = context
                .Database
                .GetDbConnection()
                .CreateCommand();

            var replay = Assert.IsType<MySqlParameter>(
                MySqlGraphCommand.BindNativeParameter(
                    command,
                    input.Parameter("replayedInput")));

            Assert.Equal(second.Value, replay.Value);
            execution.Retain(6);

            try
            {
                var snapshot = MySqlGraphNativeParameter.CaptureNative(
                    input.CreateParameter("persistedInput"));

                var payload = snapshot.WriteInputPayload(Array.MaxLength);
                var restored = MySqlGraphNativeParameter.ReadInputPayload(
                    payload,
                    payload.Length);

                payload[0] = 0;
                var restoredParameter = Assert.IsType<MySqlParameter>(
                    MySqlGraphCommand.BindNativeParameter(
                        command,
                        new MySqlGraphParameter(
                            "restoredInput",
                            input.Property.GetRelationalTypeMapping(),
                            restored.RetainInputValue(),
                            input.Property.IsNullable)));

                Assert.Equal(second.Value, restoredParameter.Value);
                Assert.Equal(
                    facets,
                    (restoredParameter.MySqlDbType, restoredParameter.Size,
                        restoredParameter.Precision, restoredParameter.Scale, restoredParameter.IsNullable));
            }
            finally
            {
                execution.Release(6);
            }

            Assert.Equal(1, calls.Count);
            var anotherBinding = GraphBinding.Create(context, typeof(InputGraph));
            Assert.Throws<GraphMutationRejectedException>(() =>
                input.RequireCurrent(frame, anotherBinding, source, role));

            using var canceled = new CancellationTokenSource();
            await canceled.CancelAsync();
            Assert.ThrowsAny<OperationCanceledException>(() =>
                MySqlGraphOwnerImageInput.Bind(frame, binding, source, role, key, canceled.Token));

            Assert.Equal(1, calls.Count);

            // WHY: Release the owner input before asserting it can no longer create a native parameter and its
            // retained charge was returned.
            // ReSharper disable once DisposeOnUsingVariable
            input.Dispose();
            Assert.Throws<ObjectDisposedException>(() => input.CreateParameter("afterDispose"));

            // Assert
            Assert.Equal(retained, execution.RetainedRecords);
            Assert.Empty(database.Probe.Commands);
            Assert.False(boundary.EffectsMayHaveDispatched);
            Assert.Equal(0, database.Probe.OpenReaders);
            Assert.Empty(context.ChangeTracker.Entries());
        }
        finally
        {
            s_calls.Value = null;
        }

        await frame.CompleteAsync(cancellationToken);
    }

    internal static void Configure(
        ModelBuilder model,
        bool binary
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<InputNode>()
            .ToTable("InputNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<InputNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<InputEdge>()
            .ToTable("InputEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<InputEdge>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<InputWindow>()
            .ToTable("InputWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<InputWindow>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var property = model
            .Entity<InputWindow>()
            .Property(row => row.Owner)
            .HasMaxLength(96);

        if (binary)
        {
            property.HasConversion(
                new ValueConverter<SimpleEdgeKey<long>, byte[]>(
                    value => EncodeBytes(value),
                    value => Decode(Encoding.UTF8.GetString(value))));
        }
        else
        {
            property.HasConversion(
                new ValueConverter<SimpleEdgeKey<long>, string>(
                    value => Encode(value),
                    value => Decode(value)));
        }

        model.HasGraph<InputGraph>(graph =>
        {
            graph
                .IsUndirected()
                .FixedInstance(7L);

            graph.HostNodes<InputNode>(node => node.HasNodeKey(row => row.Id));
            graph.Edges<InputEdge>(edge => edge
                .HasSource(row => row.From)
                .HasTarget(row => row.To)
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<InputWindow>(window =>
                        window
                            .HasEdgeKey(row => row.Owner)
                            .HasWindow(row => row.Start, row => row.End))));
        });
    }

    private static string Encode(
        SimpleEdgeKey<long> value
    )
    {
        if (s_calls.Value is { } calls)
        {
            calls.Count++;
        }

        return string.Create(CultureInfo.InvariantCulture, $"{value.First}:{value.Second}:{(int)value.Kind}");
    }

    private static byte[] EncodeBytes(
        SimpleEdgeKey<long> value
    ) => Encoding.UTF8.GetBytes(Encode(value));

    private static SimpleEdgeKey<long> Decode(
        string value
    )
    {
        var parts = value.Split(':');

        return new SimpleEdgeKey<long>(
            long.Parse(parts[0], CultureInfo.InvariantCulture),
            long.Parse(parts[1], CultureInfo.InvariantCulture),
            (EdgeKind)int.Parse(parts[2], CultureInfo.InvariantCulture));
    }

    private sealed class EncodingCalls
    {
        internal int Count { get; set; }
    }

    /// <summary>Uses the actual simple-edge auxiliary owner contract.</summary>
    public sealed class InputGraph : GraphAccess<long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class InputNode
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class InputEdge
    {
        public long Id { get; set; }
        public long From { get; set; }
        public long To { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class InputWindow
    {
        public long Id { get; set; }
        public SimpleEdgeKey<long> Owner { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
    }
}
