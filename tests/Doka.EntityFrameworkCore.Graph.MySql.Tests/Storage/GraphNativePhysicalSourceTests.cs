namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises actual physical range protection and closed native scalar pages.</summary>
public sealed class GraphNativePhysicalSourceTests
{
    private static readonly string[] s_expectedStringOneTwoThree = ["one", "two", "three"];
    private static readonly string[] s_expectedStringLetterFaceGrin = ["letter", "face", "grin"];
    private static readonly char[] s_expectedCharAud83Dud83D = ['A', '\uD83D', '\uD83D'];
    private static readonly bool[] s_expectedBoolFalseTrueTrue = [false, true, true];
    private static readonly string[] s_expectedStringZeroTwoThree = ["zero", "two", "three"];
    private static readonly string[] s_expectedStringInside = ["inside"];
    private static readonly bool[] s_expectedBoolTrueTrueFalseFalse = [true, true, false, false];
    private static readonly bool[] s_expectedBoolTrueFalseFalseFalse = [true, false, false, false];
    private static readonly bool[] s_expectedBoolFalseFalseTrueFalse = [false, false, true, false];
    private static readonly bool[] s_expectedBoolTrueFalse = [true, false];
    private readonly GraphDatabaseFixture _fixture;

    public GraphNativePhysicalSourceTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Uses genuine and substituted readers at the range and bounded-page boundaries.</summary>
    public static TheoryData<string, string, bool, bool> ReaderCases
    {
        get
        {
            var cases = new TheoryData<string, string, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var mode in new[]
                    {
                        "wrap",
                        "suppress",
                        "rewrite",
                        "throw",
                        "dispose",
                    })
                {
                    cases.Add(target.Alias, mode, false, false);
                    cases.Add(target.Alias, mode, true, false);
                    cases.Add(target.Alias, mode, true, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Redirects a genuinely empty requested range to another actual native key.</summary>
    public static TheoryData<string, string, bool> RedirectCases
    {
        get
        {
            var cases = new TheoryData<string, string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var stage in new[] { "initialized", "executing" })
                {
                    cases.Add(target.Alias, stage, false);
                    cases.Add(target.Alias, stage, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Exercises empty and populated native gap protection without elapsed-time assertions.</summary>
    public static TheoryData<string, bool> RangeCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Exercises execution-owned bounds and the actual caller cancellation token.</summary>
    public static TheoryData<string, string> BudgetCases
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var mode in new[] { "retained", "examined", "elapsed", "cancel" })
                {
                    cases.Add(target.Alias, mode);
                }
            }

            return cases;
        }
    }

    /// <summary>Uses roundtripping and lossy model decoders over the same genuine native primary keys.</summary>
    public static TheoryData<string, bool> ConvertedKeyCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Uses the actual native reader callbacks on one bounded point-group result.</summary>
    public static TheoryData<string, string> PointReaderCases
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var mode in new[]
                    {
                        "wrap",
                        "suppress",
                        "rewrite",
                        "throw",
                        "dispose",
                    })
                {
                    cases.Add(target.Alias, mode);
                }
            }

            return cases;
        }
    }

    /// <summary>Mutates actual point parameters in each final native command callback.</summary>
    public static TheoryData<string, string> PointParameterCases
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, "initialized");
                cases.Add(target.Alias, "executing");
            }

            return cases;
        }
    }

    /// <summary>Uses too many mask groups and an incomplete actual primary-key tuple.</summary>
    public static TheoryData<string, bool> PointBoundCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Retains native CI predicates, every PK component and independent mutable seek snapshots.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_CompositeNativePages_KeepConvertedValuesAndIndependentSeekSnapshots(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        var scope = Property(metadata, nameof(PhysicalRow.Scope));
        var token = Property(metadata, nameof(PhysicalRow.Token));
        var id = Property(metadata, nameof(PhysicalRow.Id));
        var code = Property(metadata, nameof(PhysicalRow.Code));
        var kind = Property(metadata, nameof(PhysicalRow.Kind));
        var prefix = new Dictionary<IProperty, object?> { [scope] = "ALPHA" };
        using var observation = database.Probe.Observe();
        var actual = new List<NativeCode>();
        var comparisons = new List<(bool Kind, bool Code)>();

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(frame, metadata, prefix, cancellationToken))
        using (var cursor = range.OpenCursor(
            [code, kind],
            [
                new MySqlGraphNativeProtectionRead.Comparison(kind, kind, "d"),
                new MySqlGraphNativeProtectionRead.Comparison(code, code, new NativeCode("ONE")),
            ]))
        {
            prefix[scope] = "other";

            while (await cursor.ReadAsync(1, cancellationToken) is { } page)
            {
                using (page)
                {
                    actual.Add(Assert.IsType<NativeCode>(page.Value(0, code)));
                    comparisons.Add((page.Comparison(0, 0), page.Comparison(0, 1)));
                    Assert.IsType<Guid>(page.Value(0, id));

                    // WHY: The next query must retain the actual last PK, not this mutable page value.
                    Array.Fill(Assert.IsType<byte[]>(page.Value(0, token)), (byte)255);
                    var interleaved = await ScalarAsync(context, "SELECT 1", cancellationToken);
                    Assert.Equal(1L, interleaved);
                }
            }

            Assert.Null(await cursor.ReadAsync(1, cancellationToken));
        }

        var commands = database.Probe.Commands;
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(new[] { new NativeCode("one"), new NativeCode("two"), new NativeCode("three") }, actual);
        Assert.Equal(new[] { (true, true), (false, false), (true, false) }, comparisons);
        var physical = commands
            .Where(command => IsPhysical(command.Sql))
            .ToArray();

        Assert.DoesNotContain("LIMIT", physical[0].Sql, StringComparison.Ordinal);
        Assert.All(
            physical.Skip(1),
            command => Assert.Contains(
                "LIMIT 1 FOR UPDATE",
                command.Sql,
                StringComparison.Ordinal));

        Assert.Contains(
            physical.Skip(2),
            command => command.Parameters.Count(parameter =>
                    parameter.Name.StartsWith("@after", StringComparison.Ordinal))
                == 4);

        Assert.All(commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Same(host, context.Database.CurrentTransaction);
    }

    /// <summary>Combines disjoint protected prefixes without accepting another requested prefix by mutation.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_AlternativeRanges_PageEachActualRowOnce(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        var scope = Property(metadata, nameof(PhysicalRow.Scope));
        var code = Property(metadata, nameof(PhysicalRow.Code));
        var alternative = new Dictionary<IProperty, object?> { [scope] = "OTHER" };
        var actual = new List<NativeCode>();

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?> { [scope] = "alpha" },
            cancellationToken,
            alternative))
        using (var cursor = range.OpenCursor([code]))
        {
            alternative.Clear();

            while (await cursor.ReadAsync(2, cancellationToken) is { } page)
            {
                using (page)
                {
                    for (var index = 0; index < page.Count; index++)
                    {
                        actual.Add(Assert.IsType<NativeCode>(page.Value(index, code)));
                    }
                }
            }
        }

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(
            new[]
            {
                new NativeCode("one"), new NativeCode("two"), new NativeCode("three"), new NativeCode("outside"),
            },
            actual);

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(host, context.Database.CurrentTransaction);
    }

    /// <summary>Keeps requested mutable native prefix values separate from caller and page buffers.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_CompletePrefixSnapshots_DoNotShareCallerOrPageByteArrays(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        var token = Property(metadata, nameof(PhysicalRow.Token));
        var code = Property(metadata, nameof(PhysicalRow.Code));
        byte[] caller = [1];
        var prefix = new Dictionary<IProperty, object?>
        {
            [Property(metadata, nameof(PhysicalRow.Scope))] = "ALPHA",
            [Property(metadata, nameof(PhysicalRow.Ordinal))] = 1,
            [token] = caller,
            [Property(metadata, nameof(PhysicalRow.Id))] = new Guid(1, 0, 0, new byte[8]),
        };

        NativeCode? first;
        NativeCode? replay;

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(frame, metadata, prefix, cancellationToken))
        {
            caller[0] = 255;

            using (var cursor = range.OpenCursor([code]))
            using (var page = await cursor.ReadAsync(1, cancellationToken))
            {
                first = page is null
                    ? null
                    : (NativeCode)page.Value(0, code)!;

                if (page is not null)
                {
                    ((byte[])page.Value(0, token)!)[0] = 254;
                }
            }

            using (var cursor = range.OpenCursor([code]))
            using (var page = await cursor.ReadAsync(1, cancellationToken))
            {
                replay = page is null
                    ? null
                    : (NativeCode)page.Value(0, code)!;
            }
        }

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(new NativeCode("one"), first);
        Assert.Equal(first, replay);
        Assert.Equal(255, caller[0]);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Drains the whole physical range while selecting only the leaf's intrinsic native type.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_SelectedTphLeafPages_DoNotMaterializeSiblingNullableColumns(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureLeaves,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            seed.AddRange(
                new SelectedLeaf
                {
                    Scope = "alpha",
                    Ordinal = 1,
                    Required = "actual leaf",
                },
                new OtherLeaf
                {
                    Scope = "alpha",
                    Ordinal = 2,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = context.Model.FindEntityType(typeof(SelectedLeaf))
            ?? throw new InvalidOperationException("The selected actual TPH leaf is absent.");

        var required = Property(metadata, nameof(SelectedLeaf.Required));
        using var observation = database.Probe.Observe();
        string? actual;
        bool ended;

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?> { [Property(metadata, nameof(LeafRow.Scope))] = "ALPHA" },
            cancellationToken))
        using (var cursor = range.OpenCursor([required]))
        {
            using (var page = await cursor.ReadAsync(1, cancellationToken))
            {
                actual = page is null
                    ? null
                    : (string)page.Value(0, required)!;
            }

            using var last = await cursor.ReadAsync(1, cancellationToken);
            ended = last is null;
        }

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal("actual leaf", actual);
        Assert.True(ended);
        var physical = database
            .Probe
            .Commands
            .Where(command => command.Sql.Contains(
                "FROM `PhysicalLeaves`",
                StringComparison.Ordinal))
            .ToArray();

        Assert.DoesNotContain("`Kind`", physical[0].Sql, StringComparison.Ordinal);
        var maximumReads = physical
            .Where(command => IsMaximum(command.Sql))
            .ToArray();

        var payloadReads = physical
            .Where(command => IsPayload(command.Sql))
            .ToArray();

        Assert.Equal(2, maximumReads.Length);
        Assert.Equal(2, payloadReads.Length);
        Assert.All(
            maximumReads,
            command =>
            {
                Assert.DoesNotContain("`p`.`Kind`", command.Sql, StringComparison.Ordinal);
                Assert.DoesNotContain("`p`.`Required`", command.Sql, StringComparison.Ordinal);
                Assert.Contains("__doka_advance", command.Sql, StringComparison.Ordinal);
            });

        Assert.All(
            payloadReads,
            command =>
            {
                Assert.Contains("`p`.`Kind`", command.Sql, StringComparison.Ordinal);
                Assert.Contains("`p`.`Required`", command.Sql, StringComparison.Ordinal);
                Assert.Contains(command.Parameters, parameter => parameter.Value is "S");
            });

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Uses native lock-wait errors to prove the complete acquired range before reading a page.</summary>
    [Theory]
    [MemberData(nameof(RangeCases))]
    public async Task AcquireAsync_FullRange_DrainProtectsInsertGapsBeforeAnyBoundedPage(
        string target,
        bool empty
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        var requested = empty
            ? "missing"
            : "ALPHA";

        await using var competing = new MySqlConnection(context.Database.GetConnectionString());
        await competing.OpenAsync(cancellationToken);
        await ExecuteAsync(competing, "SET SESSION innodb_lock_wait_timeout = 1", cancellationToken);
        await using var competingTransaction = await competing.BeginTransactionAsync(cancellationToken);

        // Act
        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?> { [Property(metadata, nameof(PhysicalRow.Scope))] = requested },
            cancellationToken);

        await using var insert = competing.CreateCommand();
        insert.Transaction = competingTransaction;
        insert.CommandText = """
        INSERT INTO `PhysicalRows` (`Scope`, `Ordinal`, `Token`, `Id`, `Code`, `Kind`)
        VALUES (@scope, 9, X'09', '00000000-0000-0000-0000-000000000009', 'waiting', 'D')
        """;

        insert.Parameters.AddWithValue("@scope", requested);
        var failure = await Record.ExceptionAsync(async () => await insert.ExecuteNonQueryAsync(cancellationToken));
        using var cursor = range.OpenCursor([Property(metadata, nameof(PhysicalRow.Code))]);
        using var page = await cursor.ReadAsync(1, cancellationToken);
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(
            1205,
            Assert.IsType<MySqlException>(failure)
                .Number);

        Assert.Equal(
            empty
                ? 0
                : 1,
            page?.Count ?? 0);

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
    }

    /// <summary>Ignores wrapper values, rejects fabricated dispatch and preserves actual disposal failures.</summary>
    [Theory]
    [MemberData(nameof(ReaderCases))]
    public async Task AcquireAsync_NativeReaderOriginAndCleanup_AreRequiredAtEachBoundary(
        string target,
        string mode,
        bool pageBoundary,
        bool payloadOnly
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        var primary = new InvalidOperationException("actual physical callback failure");
        var callback = new ReaderFault(mode, pageBoundary, primary, payloadOnly: payloadOnly);
        await using var context = database.CreateContext(interceptor: callback);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        var code = Property(metadata, nameof(PhysicalRow.Code));
        NativeCode? actual = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var range = await MySqlGraphPhysicalSource.AcquireAsync(
                frame,
                metadata,
                new Dictionary<IProperty, object?> { [Property(metadata, nameof(PhysicalRow.Scope))] = "alpha" },
                cancellationToken);

            using var cursor = range.OpenCursor([code]);
            using var page = await cursor.ReadAsync(1, cancellationToken);
            actual = Assert.IsType<NativeCode>(
                (page ?? throw new InvalidOperationException("No native row."))
                .Value(0, code));
        });

        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, cancellationToken);
        }

        // Assert
        Assert.Equal(
            pageBoundary && !payloadOnly && mode is "wrap"
                ? 2
                : 1,
            callback.Calls);

        Assert.Equal(
            pageBoundary && !payloadOnly
                ? 1
                : 0,
            callback.MaximumCalls);

        Assert.Equal(
            pageBoundary && (payloadOnly || mode is "wrap")
                ? 1
                : 0,
            callback.PayloadCalls);

        Assert.Equal(
            pageBoundary
                ? 0
                : 1,
            callback.RangeCalls);

        Assert.Equal(0, callback.ManagedReads);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.False(boundary.EffectsMayHaveDispatched);

        if (mode == "wrap")
        {
            Assert.Null(failure);
            Assert.Equal(new NativeCode("one"), actual);
            Assert.True(callback.WrapperDisposed);
        }
        else if (mode is "throw" or "dispose")
        {
            Assert.Same(primary, failure);
            Assert.Null(actual);
        }
        else
        {
            Assert.NotNull(failure);
            Assert.Null(actual);
            Assert.Equal(pageBoundary, boundary.HasQualifiedRollbackMarker);
        }
    }

    /// <summary>Rejects actual final native parameter redirection before an empty prefix can gain authority.</summary>
    [Theory]
    [MemberData(nameof(RedirectCases))]
    public async Task AcquireAsync_Redirected_EmptyPrefixCannotPublishARangeOrPage(
        string target,
        string stage,
        bool pageBoundary
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        var callback = new ParameterRedirect(stage, pageBoundary);
        await using var context = database.CreateContext(interceptor: callback);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        var published = false;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var range = await MySqlGraphPhysicalSource.AcquireAsync(
                frame,
                metadata,
                new Dictionary<IProperty, object?> { [Property(metadata, nameof(PhysicalRow.Scope))] = "missing" },
                cancellationToken);

            if (pageBoundary)
            {
                using var cursor = range.OpenCursor([Property(metadata, nameof(PhysicalRow.Code))]);
                using var page = await cursor.ReadAsync(1, cancellationToken);
            }

            published = true;
        });

        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, cancellationToken);
        }

        // Assert
        Assert.Equal(1, callback.Calls);
        Assert.Equal("missing", callback.Before);
        Assert.Equal("Alpha", callback.After);
        Assert.NotNull(failure);
        Assert.False(published);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(pageBoundary, boundary.HasQualifiedRollbackMarker);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Preserves genuine cancellation and shared execution limits with every owner released.</summary>
    [Theory]
    [MemberData(nameof(BudgetCases))]
    public async Task AcquireAsync_FailedPage_KeepsExecutionOriginAndBalancesRetainedOwnership(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var clock = new ManualClock();
        using var demand = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var limits = new GraphQueryOptions
        {
            MaxRetainedSearchStates = mode == "retained"
                ? 3
                : 64,
            MaxExaminedTransitions = mode == "examined"
                ? 1000
                : null,
            MaxElapsedTime = mode == "elapsed"
                ? TimeSpan.FromSeconds(1)
                : null,
        };

        var execution =
            new GraphExecutionScope(limits, clock, observations: null, cancellationToken: cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        Exception? failure;

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?>
            {
                [Property(metadata, nameof(PhysicalRow.Scope))] = "alpha",
            },
            cancellationToken))
        using (var cursor = range.OpenCursor([Property(metadata, nameof(PhysicalRow.Code))]))
        {
            if (mode == "cancel")
            {
                await demand.CancelAsync();
            }
            else if (mode == "elapsed")
            {
                clock.Advance();
            }

            if (mode == "examined")
            {
                while (execution.RemainingTransitions is > 0)
                {
                    execution.AcquireTransition();
                }
            }

            failure = await Record.ExceptionAsync(async () =>
            {
                using var page = await cursor.ReadAsync(2, demand.Token);
            });
        }

        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The bounded page succeeded."),
            cancellationToken);

        // Assert
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.False(boundary.EffectsMayHaveDispatched);

        if (mode == "cancel")
        {
            Assert.Equal(
                demand.Token,
                Assert.IsType<OperationCanceledException>(failure, exactMatch: false)
                    .CancellationToken);
        }
        else
        {
            var budget = Assert.IsType<GraphBudgetExceededException>(failure);
            Assert.True(execution.IsOwnedBudgetFailure(budget));
        }
    }

    /// <summary>Proves genuine empty EOF with capacity for only the range and cursor.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_EmptyPage_NeedsNoFictitiousRowOrPageReservation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 2 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        bool empty;

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?> { [Property(metadata, nameof(PhysicalRow.Scope))] = "empty" },
            cancellationToken))
        using (var cursor = range.OpenCursor([Property(metadata, nameof(PhysicalRow.Code))]))
        {
            using var page = await cursor.ReadAsync(1, cancellationToken);
            empty = page is null;
        }

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.True(empty);
        Assert.Equal(2L, execution.PeakRetainedRecords);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.True(boundary.HasQualifiedRollbackMarker);
    }

    /// <summary>Retains a genuine read primary and each later cleanup failure on the existing boundary.</summary>
    [Theory]
    [MemberData(nameof(RangeCases))]
    public async Task AcquireAsync_PageReadPrimary_SurvivesOriginalOwnerDisposalFailure(
        string target,
        bool canceled
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var primary = new InvalidOperationException("actual mapped physical decoder failure");
        var cleanup = new InvalidOperationException("actual physical owner disposal failure");
        var decoder = new CodeFault(primary);
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                Configure(model);
                model
                    .Entity<PhysicalRow>()
                    .Property(row => row.Code)
                    .HasConversion(
                        new ValueConverter<NativeCode, string>(value => value.Value, value => decoder.Decode(value)));
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        using var demand = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var callback = new ReaderFault(
            "dispose",
            true,
            cleanup,
            canceled
                ? demand
                : null,
            payloadOnly: true);

        await using var context = database.CreateContext(interceptor: callback);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        Exception? failure;

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?> { [Property(metadata, nameof(PhysicalRow.Scope))] = "alpha" },
            cancellationToken))
        using (var cursor = range.OpenCursor([Property(metadata, nameof(PhysicalRow.Code))]))
        {
            decoder.Armed = !canceled;
            failure = await Record.ExceptionAsync(async () =>
            {
                using var page = await cursor.ReadAsync(1, demand.Token);
            });
        }

        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The native read succeeded."),
            cancellationToken);

        // Assert
        if (canceled)
        {
            Assert.Equal(
                demand.Token,
                Assert.IsType<OperationCanceledException>(failure, exactMatch: false)
                    .CancellationToken);
        }
        else
        {
            Assert.Same(primary, failure);
        }

        var cleanupFailure = Assert.Single(boundary.CleanupFailures);
        Assert.Same(cleanup, cleanupFailure);
        Assert.Same(failure, boundary.PrimaryFailure);
        Assert.Equal(0, callback.MaximumCalls);
        Assert.Equal(1, callback.PayloadCalls);
        Assert.True(callback.WrapperDisposed);
        Assert.Equal(0, callback.ManagedReads);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.False(boundary.EffectsMayHaveDispatched);
    }

    /// <summary>Rejects mutation of the same actual native array before publishing range or page authority.</summary>
    [Theory]
    [MemberData(nameof(RedirectCases))]
    public async Task AcquireAsync_InPlaceBinaryPrefix_ChangeCannotPublishARangeOrPage(
        string target,
        string stage,
        bool pageBoundary
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        var callback = new BinaryParameterMutation(stage, pageBoundary);
        await using var context = database.CreateContext(interceptor: callback);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        byte[] caller = [1];
        var prefix = new Dictionary<IProperty, object?>
        {
            [Property(metadata, nameof(PhysicalRow.Scope))] = "ALPHA",
            [Property(metadata, nameof(PhysicalRow.Ordinal))] = 1,
            [Property(metadata, nameof(PhysicalRow.Token))] = caller,
        };

        var published = false;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var range = await MySqlGraphPhysicalSource.AcquireAsync(
                frame,
                metadata,
                prefix,
                cancellationToken);

            if (pageBoundary)
            {
                using var cursor = range.OpenCursor([Property(metadata, nameof(PhysicalRow.Code))]);
                using var page = await cursor.ReadAsync(1, cancellationToken);
            }

            published = true;
        });

        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, cancellationToken);
        }

        var transactionActive = await MySqlTestSessionFacts.ReadTransactionActiveAsync(context, cancellationToken);

        // Assert
        Assert.Equal(1, callback.Calls);
        Assert.True(callback.NativeCommand);
        Assert.Equal(new byte[] { 1 }, callback.Before);
        Assert.Equal(new byte[] { 2 }, callback.After);
        Assert.Same(callback.BeforeReference, callback.AfterReference);
        Assert.NotSame(caller, callback.BeforeReference);
        Assert.Equal(new byte[] { 1 }, caller);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.False(published);
        Assert.Equal(0, callback.Executed);
        Assert.Equal(pageBoundary, boundary.HasQualifiedRollbackMarker);
        Assert.Same(failure, boundary.PrimaryFailure);
        Assert.Empty(boundary.CleanupFailures);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.True(transactionActive);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Detaches a real binary command despite shallow snapshots and permissive Host equality.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_ShallowProviderSnapshot_StillOwnsNativeBinaryCommandAndExpectedBytes(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        var callback = new BinaryParameterOwnership();
        await using var context = database.CreateContext(interceptor: callback);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        var token = Property(metadata, nameof(PhysicalRow.Token));
        var shallow = new ValueComparer<byte[]>(
            (left, right) => true,
            value => 0,
            value => value);

        var mapping = token
                .GetRelationalTypeMapping()
                .Clone(
                    mappingInfo: null,
                    providerValueComparer: shallow)
            ?? throw new InvalidOperationException("The actual cloned native binary mapping is absent.");

        byte[] caller = [1];
        var table = new MySqlGraphMutationTable(metadata, context.GetService<ISqlGenerationHelper>());
        var scope = Property(metadata, nameof(PhysicalRow.Scope));
        var sql = $$"""
            SELECT {{table.Column(token)}} FROM {{table.Address}}
            WHERE {{table.Column(scope)}} = @ownedScope AND {{table.Column(token)}} = @ownedBinary
            ORDER BY {{
                string.Join(", ", metadata.FindPrimaryKey()!.Properties.Select(property => table.Column(property)))
            }} LIMIT 1 FOR UPDATE
            """;

        bool found;
        bool extra;
        byte[]? actual = null;
        MySqlDataReader original;

        // Act
        using (await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?> { [Property(metadata, nameof(PhysicalRow.Scope))] = "alpha" },
            cancellationToken))
        {
            var dispatched = await MySqlGraphCommand.ReadProtectionAsync(
                frame.Lease,
                execution,
                sql,
                [
                    new MySqlGraphParameter("ownedBinary", mapping, caller, false),
                    new MySqlGraphParameter("ownedScope", scope.GetRelationalTypeMapping(), "ALPHA", false),
                ],
                cancellationToken);

            await using var returned = dispatched.Reader;
            original = dispatched.NativeReader
                ?? throw new InvalidOperationException("The actual original native binary reader is absent.");

            caller[0] = 255;
            found = await original.ReadAsync(cancellationToken);

            if (found)
            {
                actual = Assert.IsType<byte[]>(MySqlGraphValueReader.ReadValue(original, 0, mapping));
            }

            extra = await original.ReadAsync(cancellationToken);

            // WHY: Release returned before the following parent proof/frame finalization (await
            // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
            // completion/accounting boundary.
            // ReSharper disable once DisposeOnUsingVariable
            await returned.DisposeAsync();
        }

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Same(shallow, mapping.ProviderValueComparer);
        Assert.Same(caller, shallow.Snapshot(caller));
        Assert.True(shallow.Equals([1], [2]));
        Assert.Equal(1, callback.Executed);
        Assert.True(callback.NativeCommand);
        Assert.Equal(new byte[] { 1 }, callback.Before);
        Assert.NotSame(caller, callback.CommandValue);
        Assert.Equal(new byte[] { 1 }, callback.CommandValue);
        Assert.Equal(new byte[] { 255 }, caller);
        Assert.True(found);
        Assert.False(extra);
        Assert.Equal(new byte[] { 1 }, actual);
        Assert.True(original.IsClosed);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Rejects weaker native isolation before an empty physical read can certify absence.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_ReadCommitted_EmptyRangeCannotPublishPhysicalRangeOrPageCapabilities(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        var rangePublished = false;
        var cursorPublished = false;
        var pageReturned = false;
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var range = await MySqlGraphPhysicalSource.AcquireAsync(
                frame,
                metadata,
                new Dictionary<IProperty, object?> { [Property(metadata, nameof(PhysicalRow.Scope))] = "empty" },
                cancellationToken);

            rangePublished = true;
            using var cursor = range.OpenCursor([Property(metadata, nameof(PhysicalRow.Code))]);
            cursorPublished = true;
            using var page = await cursor.ReadAsync(1, cancellationToken);
            pageReturned = true;
        });

        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, cancellationToken);
        }

        var transactionActive = await MySqlTestSessionFacts.ReadTransactionActiveAsync(context, cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.False(rangePublished);
        Assert.False(cursorPublished);
        Assert.False(pageReturned);
        Assert.DoesNotContain(database.Probe.Commands, command => IsPhysical(command.Sql));
        Assert.False(boundary.ProtectionEstablished);
        Assert.False(boundary.MarkerCreationAttempted);
        Assert.False(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Same(failure, boundary.PrimaryFailure);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.True(transactionActive);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Seeks actual native keys independently of the model decoder's roundtrip behavior.</summary>
    [Theory]
    [MemberData(nameof(ConvertedKeyCases))]
    public async Task AcquireAsync_CustomConvertedPrimaryKeyPages_RetainOriginalProviderSeekAtoms(
        string target,
        bool lossyDecoder
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var codec = new ConvertedKeyCodec(lossyDecoder);
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureConvertedKeys(model, codec),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            await seed.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO `PhysicalConvertedRows` (`Scope`, `Id`, `Payload`)
                VALUES ('alpha', 101, 'one'), ('alpha', 102, 'two'), ('alpha', 103, 'three')
                """,
                cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = context.Model.FindEntityType(typeof(ConvertedPhysicalRow))
            ?? throw new InvalidOperationException("The actual converted physical table is absent.");

        var key = Property(metadata, nameof(ConvertedPhysicalRow.Id));
        var payload = Property(metadata, nameof(ConvertedPhysicalRow.Payload));
        var decoded = new List<long>();
        var payloads = new List<string>();
        var ended = false;
        codec.Reset();
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var range = await MySqlGraphPhysicalSource.AcquireAsync(
                frame,
                metadata,
                new Dictionary<IProperty, object?>
                {
                    [Property(metadata, nameof(ConvertedPhysicalRow.Scope))] = "ALPHA",
                },
                cancellationToken);

            using var cursor = range.OpenCursor([payload]);

            for (var attempt = 0; attempt < 4; attempt++)
            {
                using var page = await cursor.ReadAsync(1, cancellationToken);

                if (page is null)
                {
                    ended = true;

                    break;
                }

                decoded.Add(((ConvertedPhysicalKey)page.Value(0, key)!).Value);
                payloads.Add((string)page.Value(0, payload)!);
            }
        });

        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, cancellationToken);
        }

        // Assert
        Assert.Null(failure);
        Assert.True(ended);
        Assert.Equal(s_expectedStringOneTwoThree, payloads);
        Assert.Equal(
            lossyDecoder
                ? new long[] { 10, 10, 10 }
                : new long[] { 101, 102, 103 },
            decoded);

        Assert.Equal(0, codec.Encoded);
        Assert.Equal(3, codec.Decoded);
        var physical = database
            .Probe
            .Commands
            .Where(command => command.Sql.Contains(
                "FROM `PhysicalConvertedRows`",
                StringComparison.Ordinal))
            .ToArray();

        Assert.DoesNotContain("LIMIT", physical[0].Sql, StringComparison.Ordinal);
        var maximumReads = physical
            .Where(command => IsMaximum(command.Sql))
            .ToArray();

        var payloadReads = physical
            .Where(command => IsPayload(command.Sql))
            .ToArray();

        Assert.Equal(4, maximumReads.Length);
        Assert.Equal(3, payloadReads.Length);
        var nativePositions = new long[] { 101, 102, 103 };
        Assert.Equal(
            nativePositions,
            maximumReads
                .SelectMany(command => command.Parameters)
                .Where(parameter => parameter.Name.StartsWith("@after", StringComparison.Ordinal)
                    && parameter.Value is long)
                .Select(parameter => (long)parameter.Value!));

        Assert.Equal(
            nativePositions.Take(2),
            payloadReads
                .SelectMany(command => command.Parameters)
                .Where(parameter => parameter.Name.StartsWith("@after", StringComparison.Ordinal)
                    && parameter.Value is long)
                .Select(parameter => (long)parameter.Value!));

        Assert.All(
            payloadReads,
            command => Assert.Contains(
                command.Parameters,
                parameter =>
                    parameter.Name.StartsWith("@upper", StringComparison.Ordinal)
                    && Equals(parameter.Value, nativePositions[^1])));

        Assert.All(database.Probe.Commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Keeps complete native character keys before the mapped char customizer discards UTF16 units.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_NativeCharacterPrimaryKey_SeekRetainsCompleteSupplementaryScalarStrings(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureCharacterKeys,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            await seed.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO `PhysicalCharacterRows` (`Scope`, `Id`, `Payload`)
                VALUES ('alpha', 'A', 'letter'), ('alpha', CONVERT(X'F09F9880' USING utf8mb4), 'face'),
                ('alpha', CONVERT(X'F09F9881' USING utf8mb4), 'grin')
                """,
                cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = context.Model.FindEntityType(typeof(CharacterPhysicalRow))
            ?? throw new InvalidOperationException("The actual native character table is absent.");

        var key = Property(metadata, nameof(CharacterPhysicalRow.Id));
        var payload = Property(metadata, nameof(CharacterPhysicalRow.Payload));
        var decoded = new List<char>();
        var payloads = new List<string>();
        var ended = false;
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var range = await MySqlGraphPhysicalSource.AcquireAsync(
                frame,
                metadata,
                new Dictionary<IProperty, object?>
                {
                    [Property(metadata, nameof(CharacterPhysicalRow.Scope))] = "ALPHA",
                },
                cancellationToken);

            using var cursor = range.OpenCursor([payload]);

            for (var attempt = 0; attempt < 4; attempt++)
            {
                using var page = await cursor.ReadAsync(1, cancellationToken);

                if (page is null)
                {
                    ended = true;

                    break;
                }

                decoded.Add((char)page.Value(0, key)!);
                payloads.Add((string)page.Value(0, payload)!);
            }
        });

        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, cancellationToken);
        }

        // Assert
        Assert.Null(failure);
        Assert.True(ended);
        Assert.Equal(s_expectedStringLetterFaceGrin, payloads);
        Assert.Equal(s_expectedCharAud83Dud83D, decoded);
        var physical = database.Probe.Commands.Where(command => command.Sql.Contains(
            "FROM `PhysicalCharacterRows`",
            StringComparison.Ordinal));

        // WHY: The captured command snapshot is repeatable; maximum and payload reads need separate assertions.
        // ReSharper disable once PossibleMultipleEnumeration
        var maximumReads = physical
            .Where(command => IsMaximum(command.Sql))
            .ToArray();

        // WHY: The captured command snapshot is repeatable; maximum and payload reads need separate assertions.
        // ReSharper disable once PossibleMultipleEnumeration
        var payloadReads = physical
            .Where(command => IsPayload(command.Sql))
            .ToArray();

        Assert.Equal(4, maximumReads.Length);
        Assert.Equal(3, payloadReads.Length);
        var nativePositions = new[] { "A", "\U0001F600", "\U0001F601" };
        Assert.Equal(
            nativePositions,
            maximumReads
                .SelectMany(command => command.Parameters)
                .Where(parameter => parameter.Name.StartsWith("@after", StringComparison.Ordinal)
                    && parameter.Value is string text
                    && text != "alpha")
                .Select(parameter => Assert.IsType<string>(parameter.Value)));

        Assert.Equal(
            nativePositions.Take(2),
            payloadReads
                .SelectMany(command => command.Parameters)
                .Where(parameter => parameter.Name.StartsWith("@after", StringComparison.Ordinal)
                    && parameter.Value is string text
                    && text != "alpha")
                .Select(parameter => Assert.IsType<string>(parameter.Value)));

        Assert.All(
            payloadReads,
            command => Assert.Contains(
                command.Parameters,
                parameter =>
                    parameter.Name.StartsWith("@upper", StringComparison.Ordinal)
                    && Equals(parameter.Value, nativePositions[^1])));

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Same(host, context.Database.CurrentTransaction);
    }

    /// <summary>Keeps native numeric PK identity before the driver's tinyint Boolean normalization.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_NativeTinyintPrimaryKey_SeekRetainsDistinctNoncanonicalBooleanNumbers(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureTinyKeys,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            await seed.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO `PhysicalTinyRows` (`Scope`, `Id`, `Payload`)
                VALUES ('alpha', 0, 'zero'), ('alpha', 2, 'two'), ('alpha', 3, 'three')
                """,
                cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = context.Model.FindEntityType(typeof(TinyPhysicalRow))
            ?? throw new InvalidOperationException("The actual native tinyint table is absent.");

        var key = Property(metadata, nameof(TinyPhysicalRow.Id));
        var payload = Property(metadata, nameof(TinyPhysicalRow.Payload));
        var decoded = new List<bool>();
        var payloads = new List<string>();
        var ended = false;
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var range = await MySqlGraphPhysicalSource.AcquireAsync(
                frame,
                metadata,
                new Dictionary<IProperty, object?>
                {
                    [Property(metadata, nameof(TinyPhysicalRow.Scope))] = "ALPHA",
                },
                cancellationToken);

            using var cursor = range.OpenCursor([payload]);

            for (var attempt = 0; attempt < 4; attempt++)
            {
                using var page = await cursor.ReadAsync(1, cancellationToken);

                if (page is null)
                {
                    ended = true;

                    break;
                }

                decoded.Add((bool)page.Value(0, key)!);
                payloads.Add((string)page.Value(0, payload)!);
            }
        });

        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, cancellationToken);
        }

        // Assert
        Assert.Null(failure);
        Assert.True(ended);
        Assert.Equal(s_expectedStringZeroTwoThree, payloads);
        Assert.Equal(s_expectedBoolFalseTrueTrue, decoded);
        var physical = database.Probe.Commands.Where(command => command.Sql.Contains(
            "FROM `PhysicalTinyRows`",
            StringComparison.Ordinal));

        // WHY: The captured command snapshot is repeatable; maximum and payload reads need separate assertions.
        // ReSharper disable once PossibleMultipleEnumeration
        var maximumReads = physical
            .Where(command => IsMaximum(command.Sql))
            .ToArray();

        // WHY: The captured command snapshot is repeatable; maximum and payload reads need separate assertions.
        // ReSharper disable once PossibleMultipleEnumeration
        var payloadReads = physical
            .Where(command => IsPayload(command.Sql))
            .ToArray();

        Assert.Equal(4, maximumReads.Length);
        Assert.Equal(3, payloadReads.Length);
        var nativePositions = new long[] { 0, 2, 3 };
        Assert.Equal(
            nativePositions,
            maximumReads
                .SelectMany(command => command.Parameters)
                .Where(parameter => parameter.Name.StartsWith("@after", StringComparison.Ordinal)
                    && parameter.Value is not string)
                .Select(parameter => Convert.ToInt64(parameter.Value, CultureInfo.InvariantCulture)));

        Assert.Equal(
            nativePositions.Take(2),
            payloadReads
                .SelectMany(command => command.Parameters)
                .Where(parameter => parameter.Name.StartsWith("@after", StringComparison.Ordinal)
                    && parameter.Value is not string)
                .Select(parameter => Convert.ToInt64(parameter.Value, CultureInfo.InvariantCulture)));

        Assert.All(
            payloadReads,
            command => Assert.Contains(
                command.Parameters,
                parameter =>
                    parameter.Name.StartsWith("@upper", StringComparison.Ordinal)
                    && Equals(parameter.Value, nativePositions[^1])));

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Same(host, context.Database.CurrentTransaction);
    }

    /// <summary>Proves the actual native signed projection exposes values lost by Boolean driver getters.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteReaderAsync_NativeTinyintSignedProjection_HasAnExactIntegralDriverCarrier(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureTinyKeys,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            await seed.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO `PhysicalTinyRows` (`Scope`, `Id`, `Payload`)
                VALUES ('alpha', 0, 'zero'), ('alpha', 2, 'two'), ('alpha', 3, 'three')
                """,
                cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.GetDbTransaction();
        command.CommandText = """
        SELECT `Id`, CAST(`Id` AS SIGNED) FROM `PhysicalTinyRows` WHERE `Scope` = 'alpha' ORDER BY `Id`
        """;

        var model = new List<bool>();
        var provider = new List<long>();
        MySqlDataReader original;
        Type actualCarrier;

        // Act
        await using (var returned = await command.ExecuteReaderAsync(cancellationToken))
        {
            original = (MySqlDataReader)returned;
            actualCarrier = original.GetFieldType(1);

            while (await original.ReadAsync(cancellationToken))
            {
                model.Add(original.GetBoolean(0));
                provider.Add(original.GetInt64(1));
            }
        }

        // Assert
        Assert.Contains(actualCarrier, new[] { typeof(sbyte), typeof(short), typeof(int), typeof(long) });
        Assert.Equal(s_expectedBoolFalseTrueTrue, model);
        Assert.Equal(new long[] { 0, 2, 3 }, provider);
        Assert.True(original.IsClosed);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Replays the actual original native scope even when a Host encoder changes later.</summary>
    [Theory]
    [MemberData(nameof(RangeCases))]
    public async Task AcquireAsync_AcquiredPrefix_ReplaysOnceConvertedNativeInputForEmptyAndPopulatedRanges(
        string target,
        bool empty
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var codec = new PrefixCodec();
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigurePrefixKeys(model, codec),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            await seed.Database.ExecuteSqlRawAsync(
                "INSERT INTO `PrefixGraphs` (`Id`) VALUES (7), (8)",
                cancellationToken);

            await seed.Database.ExecuteSqlRawAsync(
                "INSERT INTO `PrefixNodes` (`StorageId`, `Scope`, `Id`, `Payload`) VALUES (102, 8, 2, 'outside')",
                cancellationToken);

            if (!empty)
            {
                await seed.Database.ExecuteSqlRawAsync(
                    "INSERT INTO `PrefixNodes` (`StorageId`, `Scope`, `Id`, `Payload`) VALUES (101, 7, 1, 'inside')",
                    cancellationToken);
            }
        }

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = context.Model.FindEntityType(typeof(PrefixNode))
            ?? throw new InvalidOperationException("The actual automatic-index prefix source is absent.");

        var payload = Property(metadata, nameof(PrefixNode.Payload));
        var actual = new List<string>();
        var ended = false;
        codec.Reset();
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var range = await MySqlGraphPhysicalSource.AcquireAsync(
                frame,
                metadata,
                new Dictionary<IProperty, object?>
                {
                    [Property(metadata, nameof(PrefixNode.Scope))] = new PrefixKey(7),
                },
                cancellationToken);

            using var cursor = range.OpenCursor([payload]);

            for (var attempt = 0; attempt < 3; attempt++)
            {
                using var page = await cursor.ReadAsync(1, cancellationToken);

                if (page is null)
                {
                    ended = true;

                    break;
                }

                actual.Add((string)page.Value(0, payload)!);
            }
        });

        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, cancellationToken);
        }

        // Assert
        Assert.Null(failure);
        Assert.True(ended);
        Assert.Equal(
            empty
                ? []
                : s_expectedStringInside,
            actual);

        Assert.Equal(1, codec.Encoded);
        var physical = database
            .Probe
            .Commands
            .Where(command => command.Sql.Contains(
                "FROM `PrefixNodes`",
                StringComparison.Ordinal))
            .ToArray();

        Assert.True(physical.Length >= 2);
        Assert.All(
            physical,
            command =>
            {
                var prefix = Assert.Single(command.Parameters, parameter => parameter.Name == "@guard0");
                Assert.Equal(7L, Convert.ToInt64(prefix.Value, CultureInfo.InvariantCulture));
            });

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Rejects invalid finite point shapes before any native point result can be published.</summary>
    [Theory]
    [MemberData(nameof(PointBoundCases))]
    public async Task AcquireAsync_PointGroupShapeAndMaskBounds_FailBeforeNativeMatchRead(
        string target,
        bool incompleteTuple
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        var groups = incompleteTuple
            ? new[] { new MySqlGraphPhysicalSource.PointGroup(new object?[] { "alpha", 1, new byte[] { 1 } }) }
            : Enumerable
                .Range(0, 65)
                .Select(_ => new MySqlGraphPhysicalSource.PointGroup(Point("alpha", 1, 1)))
                .ToArray();

        Exception? failure;
        NativeCommandObservation[] commands;

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?> { [Property(metadata, nameof(PhysicalRow.Scope))] = "alpha" },
            cancellationToken))
        using (database.Probe.Observe())
        {
            failure = await Record.ExceptionAsync(async () =>
            {
                using var page = await range.ReadGroupsAsync(
                    [Property(metadata, nameof(PhysicalRow.Code))],
                    groups,
                    cancellationToken);
            });

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            commands = database.Probe.Commands.ToArray();
        }

        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The invalid point set succeeded."),
            cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.DoesNotContain(commands, command => command.Sql.Contains("__doka_matches", StringComparison.Ordinal));
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
    }

    /// <summary>Returns each real row once while native aliases can match multiple candidate groups.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_PointGroups_ReturnCompleteRealRowsOnceWithNativeMatchMembership(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        var code = Property(metadata, nameof(PhysicalRow.Code));
        MySqlGraphPhysicalSource.PointGroup[] groups =
        [
            new(Point("alpha", 1, 1), Point("ALPHA", 1, 2)),
            new(Point("ALPHA", 1, 1)),
            new(Point("alpha", 2, 3)),
            new(Point("other", 4, 4)),
        ];

        var actual = new List<NativeCode>();
        var matches = new List<bool[]>();
        NativeCommandObservation[] commands;

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?> { [Property(metadata, nameof(PhysicalRow.Scope))] = "alpha" },
            cancellationToken))
        using (database.Probe.Observe())
        {
            using var page = await range.ReadGroupsAsync([code], groups, cancellationToken);

            if (page is not null)
            {
                for (var row = 0; row < page.Count; row++)
                {
                    actual.Add((NativeCode)page.Value(row, code)!);
                    matches.Add(
                        Enumerable
                            .Range(0, groups.Length)
                            .Select(group => page.Matches(row, group))

                            // WHY: Keep this eager materialization explicit instead of using a spread.
                            // ReSharper disable once UseCollectionExpression
                            .ToArray());
                }
            }

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            commands = database.Probe.Commands.ToArray();
        }

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(new[] { new NativeCode("one"), new NativeCode("two"), new NativeCode("three") }, actual);
        Assert.Equal(s_expectedBoolTrueTrueFalseFalse, matches[0]);
        Assert.Equal(s_expectedBoolTrueFalseFalseFalse, matches[1]);
        Assert.Equal(s_expectedBoolFalseFalseTrueFalse, matches[2]);
        var point = Assert.Single(
            commands,
            command => command.Sql.Contains("__doka_matches", StringComparison.Ordinal));

        Assert.DoesNotContain("LIMIT", point.Sql, StringComparison.Ordinal);
        Assert.Contains("FOR UPDATE", point.Sql, StringComparison.Ordinal);
        Assert.Equal(21, point.Parameters.Count);
        Assert.All(commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Preserves the actual unsigned 64th bit without duplicating forward/reverse aliases.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_PointGroups_PreserveAll64NativeMaskBitsAndReuseParameterSlots(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 512 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        var groups = Enumerable
            .Range(0, 64)
            .Select(_ => new MySqlGraphPhysicalSource.PointGroup(
                Point("alpha", 1, 1),
                Point("ALPHA", 1, 1)))
            .ToArray();

        int count;
        bool[] matches = [];
        NativeCommandObservation[] commands;

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?> { [Property(metadata, nameof(PhysicalRow.Scope))] = "alpha" },
            cancellationToken))
        using (database.Probe.Observe())
        {
            using var page = await range.ReadGroupsAsync(
                [Property(metadata, nameof(PhysicalRow.Code))],
                groups,
                cancellationToken);

            count = page?.Count ?? 0;

            if (page is not null)
            {
                matches = Enumerable
                    .Range(0, 64)
                    .Select(group => page.Matches(0, group))

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray();
            }

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            commands = database.Probe.Commands.ToArray();
        }

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(1, count);
        Assert.Equal(64, matches.Length);
        Assert.All(matches, Assert.True);
        var point = Assert.Single(
            commands,
            command => command.Sql.Contains("__doka_matches", StringComparison.Ordinal));

        Assert.Equal(513, point.Parameters.Count);
        Assert.DoesNotContain("LIMIT", point.Sql, StringComparison.Ordinal);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(boundary.CleanupFailures);
    }

    /// <summary>Observes genuine empty point EOF without allocating a result page or fictitious row.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_EmptyPointGroups_NeedOnlyHeldRangeAndInputTupleReservations(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        bool empty;

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?> { [Property(metadata, nameof(PhysicalRow.Scope))] = "alpha" },
            cancellationToken))
        {
            using var page = await range.ReadGroupsAsync(
                [Property(metadata, nameof(PhysicalRow.Code))],
                [new MySqlGraphPhysicalSource.PointGroup(Point("alpha", 99, 99))],
                cancellationToken);

            empty = page is null;
        }

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.True(empty);
        Assert.Equal(3L, execution.PeakRetainedRecords);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
    }

    /// <summary>Snapshots all caller point coordinates before the first native qualification await.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_PointInputs_RemainIndependentWhenCallerMutatesDuringNativeQualification(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        var values = Point("alpha", 1, 1);
        var callback = new PointCallerMutation(values);
        await using var context = database.CreateContext(interceptor: callback);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        int count;
        bool matched;

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?> { [Property(metadata, nameof(PhysicalRow.Scope))] = "alpha" },
            cancellationToken))
        {
            callback.Armed = true;
            using var page = await range.ReadGroupsAsync(
                [Property(metadata, nameof(PhysicalRow.Code))],
                [new MySqlGraphPhysicalSource.PointGroup(values)],
                cancellationToken);

            count = page?.Count ?? 0;
            matched = page?.Matches(0, 0) is true;
        }

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(1, callback.Calls);
        Assert.Equal("other", values[0]);
        Assert.Equal(new byte[] { 255 }, (byte[])values[2]!);
        Assert.Equal(1, count);
        Assert.True(matched);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Requires genuine native point values and the original EF owner even under Host callbacks.</summary>
    [Theory]
    [MemberData(nameof(PointReaderCases))]
    public async Task AcquireAsync_PointGroupReaderOriginAndCleanup_RemainAuthoritative(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        var primary = new InvalidOperationException("actual point reader callback failure");
        var callback = new PointReadFault(mode, primary);
        await using var context = database.CreateContext(interceptor: callback);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        NativeCode? actual = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var range = await MySqlGraphPhysicalSource.AcquireAsync(
                frame,
                metadata,
                new Dictionary<IProperty, object?> { [Property(metadata, nameof(PhysicalRow.Scope))] = "alpha" },
                cancellationToken);

            var code = Property(metadata, nameof(PhysicalRow.Code));
            using var page = await range.ReadGroupsAsync(
                [code],
                [new MySqlGraphPhysicalSource.PointGroup(Point("alpha", 1, 1))],
                cancellationToken);

            actual = page is null
                ? null
                : (NativeCode)page.Value(0, code)!;
        });

        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, cancellationToken);
        }

        // Assert
        Assert.Equal(1, callback.Calls);
        Assert.Equal(0, callback.ManagedReads);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.False(boundary.EffectsMayHaveDispatched);

        if (mode == "wrap")
        {
            Assert.Null(failure);
            Assert.Equal(new NativeCode("one"), actual);
            Assert.True(callback.WrapperDisposed);
        }
        else if (mode is "throw" or "dispose")
        {
            Assert.Same(primary, failure);
            Assert.Null(actual);
        }
        else
        {
            Assert.NotNull(failure);
            Assert.Null(actual);
        }
    }

    /// <summary>Rejects actual in-place native point-parameter changes before returning match evidence.</summary>
    [Theory]
    [MemberData(nameof(PointParameterCases))]
    public async Task AcquireAsync_PointGroupParameterMutation_CannotPublishNativeMatches(
        string target,
        string stage
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        var callback = new PointParameterMutation(stage);
        await using var context = database.CreateContext(interceptor: callback);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        var values = Point("alpha", 1, 1);
        var published = false;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var range = await MySqlGraphPhysicalSource.AcquireAsync(
                frame,
                metadata,
                new Dictionary<IProperty, object?> { [Property(metadata, nameof(PhysicalRow.Scope))] = "alpha" },
                cancellationToken);

            using var page = await range.ReadGroupsAsync(
                [Property(metadata, nameof(PhysicalRow.Code))],
                [new MySqlGraphPhysicalSource.PointGroup(values)],
                cancellationToken);

            published = true;
        });

        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, cancellationToken);
        }

        // Assert
        Assert.Equal(1, callback.Calls);
        Assert.True(callback.NativeCommand);
        Assert.Same(callback.Before, callback.After);
        Assert.Equal(new byte[] { 1 }, (byte[])values[2]!);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.False(published);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(boundary.CleanupFailures);
    }

    /// <summary>Preserves each actual execution budget and caller token across bounded point lookup cleanup.</summary>
    [Theory]
    [MemberData(nameof(BudgetCases))]
    public async Task AcquireAsync_PointGroupLimitsAndCancellation_ReleaseAllCandidateAndResultOwnership(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        using var demand = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var clock = new ManualClock();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = mode == "retained"
                    ? 3
                    : 64,
                MaxExaminedTransitions = mode == "examined"
                    ? 1000
                    : null,
                MaxElapsedTime = mode == "elapsed"
                    ? TimeSpan.FromSeconds(1)
                    : null,
            },
            clock,
            observations: null,
            cancellationToken: cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        Exception? failure;

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?> { [Property(metadata, nameof(PhysicalRow.Scope))] = "alpha" },
            cancellationToken))
        {
            if (mode == "cancel")
            {
                await demand.CancelAsync();
            }
            else if (mode == "elapsed")
            {
                clock.Advance();
            }
            else if (mode == "examined")
            {
                while (execution.RemainingTransitions is > 0)
                {
                    execution.AcquireTransition();
                }
            }

            failure = await Record.ExceptionAsync(async () =>
            {
                using var page = await range.ReadGroupsAsync(
                    [Property(metadata, nameof(PhysicalRow.Code))],
                    [new MySqlGraphPhysicalSource.PointGroup(Point("alpha", 1, 1))],
                    demand.Token);
            });
        }

        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The bounded lookup succeeded."),
            cancellationToken);

        // Assert
        if (mode == "cancel")
        {
            Assert.Equal(
                demand.Token,
                Assert.IsType<OperationCanceledException>(failure, exactMatch: false)
                    .CancellationToken);
        }
        else
        {
            Assert.True(execution.IsOwnedBudgetFailure(Assert.IsType<GraphBudgetExceededException>(failure)));
        }

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
    }

    /// <summary>Keeps a real point decoder failure primary when the original EF cleanup owner also fails.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_PointGroupDecoderPrimary_RetainsLaterOriginalOwnerDisposalFailure(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var primary = new InvalidOperationException("actual point mapped decoder failure");
        var cleanup = new InvalidOperationException("actual point EF owner cleanup failure");
        var decoder = new CodeFault(primary);
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                Configure(model);
                model
                    .Entity<PhysicalRow>()
                    .Property(row => row.Code)
                    .HasConversion(
                        new ValueConverter<NativeCode, string>(value => value.Value, value => decoder.Decode(value)));
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        var callback = new PointReadFault("dispose", cleanup);
        await using var context = database.CreateContext(interceptor: callback);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        Exception? failure;

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?> { [Property(metadata, nameof(PhysicalRow.Scope))] = "alpha" },
            cancellationToken))
        {
            decoder.Armed = true;
            failure = await Record.ExceptionAsync(async () =>
            {
                using var page = await range.ReadGroupsAsync(
                    [Property(metadata, nameof(PhysicalRow.Code))],
                    [new MySqlGraphPhysicalSource.PointGroup(Point("alpha", 1, 1))],
                    cancellationToken);
            });
        }

        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The actual decoder succeeded."),
            cancellationToken);

        // Assert
        Assert.Same(primary, failure);
        var cleanupFailure = Assert.Single(boundary.CleanupFailures);
        Assert.Same(cleanup, cleanupFailure);
        Assert.True(callback.WrapperDisposed);
        Assert.Equal(0, callback.ManagedReads);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Same(host, context.Database.CurrentTransaction);
    }

    /// <summary>Reuses an observed native key without decoding it back through the Host encoder.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_ObservedRawPrimaryKeyPoint_RetainsLossyDecoderProviderIdentity(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var codec = new ConvertedKeyCodec(true);
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureConvertedKeys(model, codec),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            await seed.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO `PhysicalConvertedRows` (`Scope`, `Id`, `Payload`)
                VALUES ('alpha', 101, 'one'), ('alpha', 102, 'two')
                """,
                cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = context.Model.FindEntityType(typeof(ConvertedPhysicalRow))
            ?? throw new InvalidOperationException("The actual converted physical table is absent.");

        var key = Property(metadata, nameof(ConvertedPhysicalRow.Id));
        var payload = Property(metadata, nameof(ConvertedPhysicalRow.Payload));
        long? decoded = null;
        string? actual = null;
        var matched = false;
        codec.Reset();
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var range = await MySqlGraphPhysicalSource.AcquireAsync(
                frame,
                metadata,
                new Dictionary<IProperty, object?>
                {
                    [Property(metadata, nameof(ConvertedPhysicalRow.Scope))] = "ALPHA",
                },
                cancellationToken);

            using var cursor = range.OpenCursor([payload]);
            using var first = await cursor.ReadAsync(1, cancellationToken)
                ?? throw new InvalidOperationException("The genuine native first row is absent.");

            decoded = ((ConvertedPhysicalKey)first.Value(0, key)!).Value;
            var raw = first.ReadProviderOperand(0, key);
            using var selected = await range.ReadGroupsAsync(
                [payload],
                [new MySqlGraphPhysicalSource.PointGroup(new object?[] { "alpha", raw })],
                cancellationToken);

            if (selected is not null)
            {
                actual = (string)selected.Value(0, payload)!;
                matched = selected.Count == 1 && selected.Matches(0, 0);
            }
        });

        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, cancellationToken);
        }

        // Assert
        Assert.Null(failure);
        Assert.Equal(10L, decoded);
        Assert.Equal("one", actual);
        Assert.True(matched);
        Assert.Equal(0, codec.Encoded);
        Assert.Equal(2, codec.Decoded);
        var point = Assert.Single(
            database.Probe.Commands,
            command => command.Sql.Contains("__doka_matches", StringComparison.Ordinal));

        Assert.Contains(
            point.Parameters,
            parameter => parameter.Name.StartsWith("@point", StringComparison.Ordinal)
                && parameter.Value is 101L);

        Assert.DoesNotContain("LIMIT", point.Sql, StringComparison.Ordinal);
        Assert.All(database.Probe.Commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Uses the original sealed range prefix for complete point matches, including empty ranges.</summary>
    [Theory]
    [MemberData(nameof(RangeCases))]
    public async Task AcquireAsync_PointGroupPrefix_ReplaysOriginalNativeInputForEmptyAndPopulatedRanges(
        string target,
        bool empty
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var codec = new PrefixCodec();
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigurePrefixKeys(model, codec),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            await seed.Database.ExecuteSqlRawAsync(
                "INSERT INTO `PrefixGraphs` (`Id`) VALUES (7), (8)",
                cancellationToken);

            await seed.Database.ExecuteSqlRawAsync(
                "INSERT INTO `PrefixNodes` (`StorageId`, `Scope`, `Id`, `Payload`) VALUES (102, 8, 2, 'outside')",
                cancellationToken);

            if (!empty)
            {
                await seed.Database.ExecuteSqlRawAsync(
                    "INSERT INTO `PrefixNodes` (`StorageId`, `Scope`, `Id`, `Payload`) VALUES (101, 7, 1, 'inside')",
                    cancellationToken);
            }
        }

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = context.Model.FindEntityType(typeof(PrefixNode))
            ?? throw new InvalidOperationException("The actual automatic-index prefix source is absent.");

        var payload = Property(metadata, nameof(PrefixNode.Payload));
        var actual = new List<string>();
        bool[] matches = [];
        codec.Reset();
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var range = await MySqlGraphPhysicalSource.AcquireAsync(
                frame,
                metadata,
                new Dictionary<IProperty, object?>
                {
                    [Property(metadata, nameof(PrefixNode.Scope))] = new PrefixKey(7),
                },
                cancellationToken);

            using var selected = await range.ReadGroupsAsync(
                [payload],
                [
                    new MySqlGraphPhysicalSource.PointGroup(new object?[] { 101L }),
                    new MySqlGraphPhysicalSource.PointGroup(new object?[] { 102L }),
                ],
                cancellationToken);

            if (selected is not null)
            {
                for (var row = 0; row < selected.Count; row++)
                {
                    actual.Add((string)selected.Value(row, payload)!);
                }

                matches = [selected.Matches(0, 0), selected.Matches(0, 1)];
            }
        });

        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, cancellationToken);
        }

        // Assert
        Assert.Null(failure);
        Assert.Equal(
            empty
                ? []
                : s_expectedStringInside,
            actual);

        Assert.Equal(
            empty
                ? []
                : s_expectedBoolTrueFalse,
            matches);

        Assert.Equal(1, codec.Encoded);
        var physical = database
            .Probe
            .Commands
            .Where(command => command.Sql.Contains(
                "FROM `PrefixNodes`",
                StringComparison.Ordinal))
            .ToArray();

        Assert.Equal(2, physical.Length);
        Assert.Single(physical, command => command.Sql.Contains("__doka_matches", StringComparison.Ordinal));
        Assert.All(
            physical,
            command =>
            {
                var prefix = Assert.Single(command.Parameters, parameter => parameter.Name == "@guard0");
                Assert.Equal(7L, Convert.ToInt64(prefix.Value, CultureInfo.InvariantCulture));
                Assert.Equal(0, command.OpenReadersAtStart);
            });

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Prevents authentic raw scalar lineage from becoming permission for another mapped column.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_ObservedRawOperand_CannotReplaceAnotherActualPrimaryKeyProperty(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var codec = new ConvertedKeyCodec(true);
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureConvertedKeys(model, codec),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            await seed.Database.ExecuteSqlRawAsync(
                "INSERT INTO `PhysicalConvertedRows` (`Scope`, `Id`, `Payload`) VALUES ('alpha', 101, 'one')",
                cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = context.Model.FindEntityType(typeof(ConvertedPhysicalRow))
            ?? throw new InvalidOperationException("The actual converted physical table is absent.");

        var payload = Property(metadata, nameof(ConvertedPhysicalRow.Payload));
        codec.Reset();
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var range = await MySqlGraphPhysicalSource.AcquireAsync(
                frame,
                metadata,
                new Dictionary<IProperty, object?>
                {
                    [Property(metadata, nameof(ConvertedPhysicalRow.Scope))] = "ALPHA",
                },
                cancellationToken);

            using var cursor = range.OpenCursor([payload]);
            using var first = await cursor.ReadAsync(1, cancellationToken)
                ?? throw new InvalidOperationException("The genuine native first row is absent.");

            var raw = first.ReadProviderOperand(0, payload);
            using var selected = await range.ReadGroupsAsync(
                [payload],
                [new MySqlGraphPhysicalSource.PointGroup(new object?[] { raw, new ConvertedPhysicalKey(101) })],
                cancellationToken);
        });

        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The raw alias was accepted."),
            cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(0, codec.Encoded);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.Contains("__doka_matches", StringComparison.Ordinal));

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        var row = model.Entity<PhysicalRow>();
        row
            .ToTable("PhysicalRows")
            .UseStorageEngine("InnoDB");

        row.HasKey(value => new
        {
            value.Scope,
            value.Ordinal,
            value.Token,
            value.Id,
        });

        row
            .Property(value => value.Scope)
            .HasMaxLength(64)
            .UseCollation("utf8mb4_unicode_ci");

        row
            .Property(value => value.Token)
            .HasMaxLength(16);

        row
            .Property(value => value.Id)
            .HasConversion<GuidToStringConverter>()
            .HasColumnType("char(36)");

        row
            .Property(value => value.Code)
            .HasConversion<NativeCodeConverter>()
            .HasMaxLength(64);

        row
            .Property(value => value.Kind)
            .HasMaxLength(4)
            .UseCollation("utf8mb4_unicode_ci");

        row.HasQueryFilter(value => value.Ordinal < 0);
    }

    private static void ConfigureLeaves(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        var row = model.Entity<LeafRow>();
        row
            .ToTable("PhysicalLeaves")
            .UseStorageEngine("InnoDB");

        row.HasKey(value => new
        {
            value.Scope,
            value.Ordinal,
        });

        row
            .Property(value => value.Scope)
            .HasMaxLength(64)
            .UseCollation("utf8mb4_unicode_ci");

        row
            .HasDiscriminator<string>("Kind")
            .HasValue<SelectedLeaf>("S")
            .HasValue<OtherLeaf>("O");

        row
            .Property<string>("Kind")
            .HasMaxLength(4);

        row.HasQueryFilter(value => value.Ordinal < 0);
        model
            .Entity<SelectedLeaf>()
            .Property(value => value.Required)
            .HasMaxLength(64);
    }

    private static async Task SeedAsync(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var seed = database.CreateContext();
        seed.AddRange(
            Row("Alpha", 1, 1, "one", "D"),
            Row("Alpha", 1, 1, "two", "U", 2),
            Row("Alpha", 1, 2, "three", "d", 3),
            Row("other", 1, 4, "outside", "D"));

        await seed.SaveChangesAsync(cancellationToken);
    }

    private static PhysicalRow Row(
        string scope,
        int ordinal,
        byte token,
        string code,
        string kind,
        int? id = null
    ) => new()
    {
        Scope = scope,
        Ordinal = ordinal,
        Token = [token],
        Id = new Guid(id ?? token, 0, 0, new byte[8]),
        Code = new NativeCode(code),
        Kind = kind,
    };

    private static IEntityType Metadata(
        DbContext context
    ) => context.Model.FindEntityType(typeof(PhysicalRow))
        ?? throw new InvalidOperationException("The actual physical test table is absent.");

    private static IProperty Property(
        IEntityType metadata,
        string name
    ) => metadata.FindProperty(name)
        ?? throw new InvalidOperationException("The actual physical test property is absent.");

    private static ValueTask<MySqlGraphMutationScope> OpenAsync(
        NativeContext context,
        GraphExecutionScope execution,
        MySqlGraphMutationBoundary boundary,
        CancellationToken cancellationToken
    ) => MySqlGraphMutationScope.OpenAsync(
        context
            .Graph<NativeDirectedGraph>()
            .InGraph(702L)
            .Binding,
        execution,
        boundary,
        cancellationToken);

    private static bool IsPhysical(
        string sql
    ) => sql.Contains("FROM `PhysicalRows`", StringComparison.Ordinal);

    private static bool IsMaximum(
        string sql
    ) => sql.StartsWith("SELECT `maximum`.*", StringComparison.Ordinal);

    private static bool IsPayload(
        string sql
    ) => sql.StartsWith("SELECT `bounded`.*", StringComparison.Ordinal);

    private static async Task<long> ScalarAsync(
        DbContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;

        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    private static async Task ExecuteAsync(
        MySqlConnection connection,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static void ConfigurePrefixKeys(
        ModelBuilder model,
        PrefixCodec codec
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        var converter = new ValueConverter<PrefixKey, long>(
            value => codec.Encode(value),
            value => new PrefixKey(value));

        model
            .Entity<PrefixInstance>()
            .ToTable("PrefixGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<PrefixInstance>()
            .Property(row => row.Id)
            .HasConversion(converter)
            .ValueGeneratedNever();

        model
            .Entity<PrefixNode>()
            .ToTable("PrefixNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<PrefixNode>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<PrefixNode>()
            .Property(row => row.Scope)
            .HasConversion(converter);

        model
            .Entity<PrefixNode>()
            .Property(row => row.Payload)
            .HasMaxLength(64);

        model
            .Entity<PrefixEdge>()
            .ToTable("PrefixEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<PrefixEdge>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<PrefixEdge>()
            .Property(row => row.Scope)
            .HasConversion(converter);

        model.HasGraph<PrefixGraph>(graph =>
        {
            graph
                .HasIdentity("physical.prefix")
                .IsDirected();

            graph.Instances<PrefixInstance>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<PrefixNode>(source => source
                .HasGraphKey(row => row.Scope)
                .HasNodeKey(row => row.Id));

            graph.Edges<PrefixEdge>(source => source
                .HasGraphKey(row => row.Scope)
                .HasSource(row => row.From)
                .HasTarget(row => row.To));
        });
    }

    private static void ConfigureCharacterKeys(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        var row = model.Entity<CharacterPhysicalRow>();
        row
            .ToTable("PhysicalCharacterRows")
            .UseStorageEngine("InnoDB");

        row.HasKey(value => new
        {
            value.Scope,
            value.Id,
        });

        row
            .Property(value => value.Scope)
            .HasMaxLength(64)
            .UseCollation("utf8mb4_unicode_ci");

        row
            .Property(value => value.Id)
            .HasColumnType("char(1)")
            .HasMaxLength(1)
            .UseCollation("utf8mb4_bin");

        row
            .Property(value => value.Payload)
            .HasMaxLength(64);
    }

    private static void ConfigureTinyKeys(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        var row = model.Entity<TinyPhysicalRow>();
        row
            .ToTable("PhysicalTinyRows")
            .UseStorageEngine("InnoDB");

        row.HasKey(value => new
        {
            value.Scope,
            value.Id,
        });

        row
            .Property(value => value.Scope)
            .HasMaxLength(64)
            .UseCollation("utf8mb4_unicode_ci");

        row
            .Property(value => value.Id)
            .HasColumnType("tinyint(1)")
            .ValueGeneratedNever();

        row
            .Property(value => value.Payload)
            .HasMaxLength(64);
    }

    private static void ConfigureConvertedKeys(
        ModelBuilder model,
        ConvertedKeyCodec codec
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        var row = model.Entity<ConvertedPhysicalRow>();
        row
            .ToTable("PhysicalConvertedRows")
            .UseStorageEngine("InnoDB");

        row.HasKey(value => new
        {
            value.Scope,
            value.Id,
        });

        row
            .Property(value => value.Scope)
            .HasMaxLength(64)
            .UseCollation("utf8mb4_unicode_ci");

        row
            .Property(value => value.Id)
            .HasConversion(
                new ValueConverter<ConvertedPhysicalKey, long>(
                    value => codec.Encode(value),
                    value => codec.Decode(value)))
            .ValueGeneratedNever();

        row
            .Property(value => value.Payload)
            .HasMaxLength(64);
    }

    private static object?[] Point(
        string scope,
        byte token,
        int id
    ) => [scope, 1, new[] { token }, new Guid(id, 0, 0, new byte[8])];

    private static bool IsPoint(
        string sql
    ) => IsPhysical(sql)
        && sql.Contains("__doka_matches", StringComparison.Ordinal);

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class PhysicalRow : INativeHostEntity
    {
        public PhysicalRow()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        public string Scope { get; set; } = string.Empty;
        public int Ordinal { get; set; }
        public byte[] Token { get; set; } = [];
        public Guid Id { get; set; }
        public NativeCode Code { get; set; }
        public string Kind { get; set; } = string.Empty;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private abstract class LeafRow : INativeHostEntity
    {
        public string Scope { get; set; } = string.Empty;
        public int Ordinal { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class SelectedLeaf : LeafRow
    {
        public string Required { get; set; } = string.Empty;
    }

    private sealed class OtherLeaf : LeafRow;

    private sealed class ManualClock : TimeProvider
    {
        private long _timestamp;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Volatile.Read(ref _timestamp);
        internal void Advance() => Interlocked.Add(ref _timestamp, TimeSpan.TicksPerSecond);
    }

    private sealed class CodeFault
    {
        private readonly Exception _failure;

        public CodeFault(
            Exception failure
        )
        {
            _failure = failure;
        }

        internal bool Armed { get; set; }

        internal NativeCode Decode(
            string value
        ) => Armed
            ? throw _failure
            : new NativeCode(value);
    }

    private readonly record struct PrefixKey(long Value);

    private sealed class PrefixGraph : GraphAccess<PrefixKey, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class PrefixInstance
    {
        public PrefixKey Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class PrefixNode
    {
        public long StorageId { get; set; }
        public PrefixKey Scope { get; set; }
        public long Id { get; set; }
        public string Payload { get; set; } = string.Empty;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class PrefixEdge
    {
        public long StorageId { get; set; }
        public PrefixKey Scope { get; set; }
        public long From { get; set; }
        public long To { get; set; }
    }

    private sealed class PrefixCodec
    {
        internal int Encoded { get; private set; }

        internal long Encode(
            PrefixKey value
        )
        {
            Encoded++;

            return value.Value
                + (Encoded == 1
                    ? 0
                    : 1);
        }

        internal void Reset() => Encoded = 0;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class CharacterPhysicalRow : INativeHostEntity
    {
        public string Scope { get; set; } = string.Empty;
        public char Id { get; set; }
        public string Payload { get; set; } = string.Empty;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class TinyPhysicalRow : INativeHostEntity
    {
        public string Scope { get; set; } = string.Empty;
        public bool Id { get; set; }
        public string Payload { get; set; } = string.Empty;
    }

    private readonly record struct ConvertedPhysicalKey(long Value);

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ConvertedPhysicalRow : INativeHostEntity
    {
        public ConvertedPhysicalRow()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        public string Scope { get; set; } = string.Empty;
        public ConvertedPhysicalKey Id { get; set; }
        public string Payload { get; set; } = string.Empty;
    }

    private sealed class ConvertedKeyCodec
    {
        private readonly bool _lossyDecoder;

        public ConvertedKeyCodec(
            bool lossyDecoder
        )
        {
            _lossyDecoder = lossyDecoder;
        }

        internal int Encoded { get; private set; }
        internal int Decoded { get; private set; }

        internal long Encode(
            ConvertedPhysicalKey value
        )
        {
            Encoded++;

            return value.Value;
        }

        internal ConvertedPhysicalKey Decode(
            long value
        )
        {
            Decoded++;

            return new ConvertedPhysicalKey(
                _lossyDecoder
                    ? value / 10
                    : value);
        }

        internal void Reset()
        {
            Encoded = 0;
            Decoded = 0;
        }
    }

    private sealed class PointCallerMutation : DbCommandInterceptor
    {
        private readonly object?[] _values;

        public PointCallerMutation(
            object?[] values
        )
        {
            _values = values;
        }

        internal bool Armed { get; set; }
        internal int Calls { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed)
            {
                Armed = false;
                Calls++;
                _values[0] = "other";
                ((byte[])_values[2]!)[0] = 255;
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed class PointParameterMutation : DbCommandInterceptor
    {
        private readonly string _stage;

        public PointParameterMutation(
            string stage
        )
        {
            _stage = stage;
        }

        internal int Calls { get; private set; }
        internal bool NativeCommand { get; private set; }
        internal object? Before { get; private set; }
        internal object? After { get; private set; }

        public override DbCommand CommandInitialized(
            CommandEndEventData eventData,
            DbCommand result
        )
        {
            if (_stage == "initialized")
            {
                Mutate(result);
            }

            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (_stage == "executing")
            {
                Mutate(command);
            }

            return ValueTask.FromResult(result);
        }

        private void Mutate(
            DbCommand command
        )
        {
            if (!IsPoint(command.CommandText))
            {
                return;
            }

            Calls++;
            NativeCommand = command is MySqlCommand;
            var parameter = command
                .Parameters
                .Cast<DbParameter>()
                .First(value => value.Value is byte[]);

            Before = parameter.Value;
            ((byte[])parameter.Value!)[0] = 255;
            After = parameter.Value;
        }
    }

    private sealed class PointReadFault : DbCommandInterceptor
    {
        private readonly string _mode;
        private readonly Exception _primary;

        private PhysicalReadObservation? _observation;

        public PointReadFault(
            string mode,
            Exception primary
        )
        {
            _mode = mode;
            _primary = primary;
        }

        internal int Calls { get; private set; }
        internal int ManagedReads => _observation?.ReadCalls ?? 0;
        internal bool WrapperDisposed => _observation?.Disposed is true;

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (IsPoint(command.CommandText)
                && _mode is "suppress" or "rewrite" or "throw")
            {
                Calls++;

                if (_mode == "throw")
                {
                    throw _primary;
                }

                if (_mode == "suppress")
                {
                    var fake = new DataTable();
                    fake.Columns.Add("Value", typeof(int));
                    fake.Rows.Add(1);

                    return ValueTask.FromResult(
                        InterceptionResult<DbDataReader>.SuppressWithResult(
                            fake.CreateDataReader()));
                }

                command.CommandText = "SELECT 1";
            }

            return ValueTask.FromResult(result);
        }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (IsPoint(command.CommandText)
                && _mode is "wrap" or "dispose")
            {
                Calls++;
                _observation = new PhysicalReadObservation();
                var wrapper = new PhysicalReader(
                    result,
                    _mode == "dispose"
                        ? _primary
                        : null,
                    _observation);

                return ValueTask.FromResult<DbDataReader>(wrapper);
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed class BinaryParameterMutation : DbCommandInterceptor
    {
        private readonly bool _pageBoundary;
        private readonly string _stage;

        public BinaryParameterMutation(
            string stage,
            bool pageBoundary
        )
        {
            _stage = stage;
            _pageBoundary = pageBoundary;
        }

        internal int Calls { get; private set; }
        internal bool NativeCommand { get; private set; }
        internal byte[]? Before { get; private set; }
        internal byte[]? After { get; private set; }
        internal object? BeforeReference { get; private set; }
        internal object? AfterReference { get; private set; }
        internal int Executed { get; private set; }

        public override DbCommand CommandInitialized(
            CommandEndEventData eventData,
            DbCommand result
        )
        {
            if (_stage == "initialized")
            {
                Mutate(result);
            }

            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (_stage == "executing")
            {
                Mutate(command);
            }

            return ValueTask.FromResult(result);
        }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (Matches(command.CommandText))
            {
                Executed++;
            }

            return ValueTask.FromResult(result);
        }

        private void Mutate(
            DbCommand command
        )
        {
            if (!Matches(command.CommandText))
            {
                return;
            }

            Calls++;
            NativeCommand = command is MySqlCommand;
            var parameter = command
                .Parameters
                .Cast<DbParameter>()
                .Single(value => value.Value is byte[]);

            var bytes = parameter.Value as byte[]
                ?? throw new InvalidOperationException("The actual physical binary parameter is absent.");

            BeforeReference = parameter.Value;
            Before = (byte[])bytes.Clone();

            // WHY: Replacing Value would miss aliases between the command and retained expected bytes.
            bytes[0] = 2;
            AfterReference = parameter.Value;
            After = (byte[])bytes.Clone();
        }

        private bool Matches(
            string sql
        ) => IsPhysical(sql)
            && sql.Contains(" LIMIT ", StringComparison.Ordinal) == _pageBoundary;
    }

    private sealed class BinaryParameterOwnership : DbCommandInterceptor
    {
        internal int Executed { get; private set; }
        internal bool NativeCommand { get; private set; }
        internal byte[]? Before { get; private set; }
        internal byte[]? CommandValue { get; private set; }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.Parameters.Contains("@ownedBinary"))
            {
                Executed++;
                NativeCommand = command is MySqlCommand;
                CommandValue = command.Parameters["@ownedBinary"].Value as byte[]
                    ?? throw new InvalidOperationException("The actual owned binary command value is absent.");

                Before = (byte[])CommandValue.Clone();
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed class ParameterRedirect : DbCommandInterceptor
    {
        private readonly bool _pageBoundary;
        private readonly string _stage;

        public ParameterRedirect(
            string stage,
            bool pageBoundary
        )
        {
            _stage = stage;
            _pageBoundary = pageBoundary;
        }

        internal int Calls { get; private set; }
        internal object? Before { get; private set; }
        internal object? After { get; private set; }

        public override DbCommand CommandInitialized(
            CommandEndEventData eventData,
            DbCommand result
        )
        {
            if (_stage == "initialized")
            {
                Redirect(result);
            }

            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (_stage == "executing")
            {
                Redirect(command);
            }

            return ValueTask.FromResult(result);
        }

        private void Redirect(
            DbCommand command
        )
        {
            if (!IsPhysical(command.CommandText)
                || command.CommandText.Contains(" LIMIT ", StringComparison.Ordinal) != _pageBoundary)
            {
                return;
            }

            Calls++;
            var parameter = command
                .Parameters
                .Cast<DbParameter>()
                .Single(value => value.Value is "missing");

            Before = parameter.Value;
            parameter.Value = "Alpha";
            After = parameter.Value;
        }
    }

    private sealed class ReaderFault : DbCommandInterceptor
    {
        private readonly CancellationTokenSource? _cancellation;
        private readonly string _mode;

        private readonly List<PhysicalReadObservation> _observations = [];
        private readonly bool _pageBoundary;
        private readonly bool _payloadOnly;
        private readonly Exception _primary;

        public ReaderFault(
            string mode,
            bool pageBoundary,
            Exception primary,
            CancellationTokenSource? cancellation = null,
            bool payloadOnly = false
        )
        {
            _mode = mode;
            _pageBoundary = pageBoundary;
            _primary = primary;
            _cancellation = cancellation;
            _payloadOnly = payloadOnly;
        }

        internal int Calls => RangeCalls + MaximumCalls + PayloadCalls;
        internal int RangeCalls { get; private set; }
        internal int MaximumCalls { get; private set; }
        internal int PayloadCalls { get; private set; }
        internal int ManagedReads => _observations.Sum(observation => observation.ReadCalls);

        internal bool WrapperDisposed => _observations.Count
            > 0
            && _observations.All(observation => observation.Disposed);

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Matches(command.CommandText)
                && _mode is "suppress" or "rewrite" or "throw")
            {
                RecordCall(command.CommandText);

                if (_mode == "throw")
                {
                    throw _primary;
                }

                if (_mode == "suppress")
                {
                    var fake = new DataTable();
                    fake.Columns.Add("Value", typeof(int));
                    fake.Rows.Add(1);

                    return ValueTask.FromResult(
                        InterceptionResult<DbDataReader>.SuppressWithResult(
                            fake.CreateDataReader()));
                }

                command.CommandText = "SELECT 1";
            }

            return ValueTask.FromResult(result);
        }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (Matches(command.CommandText)
                && _mode is "wrap" or "dispose")
            {
                RecordCall(command.CommandText);
                var observation = new PhysicalReadObservation();
                var wrapper = new PhysicalReader(
                    result,
                    _mode == "dispose"
                        ? _primary
                        : null,
                    observation);

                _observations.Add(observation);
                _cancellation?.Cancel();

                return ValueTask.FromResult<DbDataReader>(wrapper);
            }

            return ValueTask.FromResult(result);
        }

        private bool Matches(
            string sql
        ) => IsPhysical(sql)
            && sql.Contains(" LIMIT ", StringComparison.Ordinal) == _pageBoundary
            && (!_payloadOnly || IsPayload(sql));

        private void RecordCall(
            string sql
        )
        {
            if (IsMaximum(sql))
            {
                MaximumCalls++;
            }
            else if (IsPayload(sql))
            {
                PayloadCalls++;
            }
            else
            {
                RangeCalls++;
            }
        }
    }

    // WHY: Interceptors observe transferred readers but do not own them. Keep only their
    // counters after transfer so test teardown cannot hide a missing consumer disposal.
    private sealed class PhysicalReadObservation
    {
        internal int ReadCalls { get; set; }
        internal bool Disposed { get; set; }
    }

    private sealed class PhysicalReader : DbDataReader
    {
        private readonly Exception? _disposalFailure;
        private readonly DbDataReader _inner;
        private readonly PhysicalReadObservation _observation;

        public PhysicalReader(
            DbDataReader inner,
            Exception? disposalFailure,
            PhysicalReadObservation observation
        )
        {
            _inner = inner;
            _disposalFailure = disposalFailure;
            _observation = observation;
        }

        public override int Depth => _inner.Depth;
        public override int FieldCount => _inner.FieldCount;
        public override bool HasRows => _inner.HasRows;
        public override bool IsClosed => _inner.IsClosed;
        public override int RecordsAffected => _inner.RecordsAffected;

        public override object this[
            int ordinal
        ] => throw new InvalidOperationException("Fabricated wrapper value.");

        public override object this[
            string name
        ] => throw new InvalidOperationException("Fabricated wrapper value.");

        public override bool Read()
        {
            _observation.ReadCalls++;

            throw new InvalidOperationException("A Host wrapper cannot supply physical row values.");
        }

        public override Task<bool> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            _observation.ReadCalls++;

            throw new InvalidOperationException("A Host wrapper cannot supply physical row values.");
        }

        public override bool NextResult() => _inner.NextResult();

        public override bool GetBoolean(
            int ordinal
        ) => throw new InvalidOperationException("Fabricated wrapper value.");

        public override byte GetByte(
            int ordinal
        ) => _inner.GetByte(ordinal);

        public override long GetBytes(
            int ordinal,
            long offset,
            byte[]? buffer,
            int bufferOffset,
            int length
        ) => _inner.GetBytes(ordinal, offset, buffer, bufferOffset, length);

        public override char GetChar(
            int ordinal
        ) => _inner.GetChar(ordinal);

        public override long GetChars(
            int ordinal,
            long offset,
            char[]? buffer,
            int bufferOffset,
            int length
        ) => _inner.GetChars(ordinal, offset, buffer, bufferOffset, length);

        public override string GetDataTypeName(
            int ordinal
        ) => _inner.GetDataTypeName(ordinal);

        public override DateTime GetDateTime(
            int ordinal
        ) => _inner.GetDateTime(ordinal);

        public override decimal GetDecimal(
            int ordinal
        ) => _inner.GetDecimal(ordinal);

        public override double GetDouble(
            int ordinal
        ) => _inner.GetDouble(ordinal);

        public override Type GetFieldType(
            int ordinal
        ) => _inner.GetFieldType(ordinal);

        public override float GetFloat(
            int ordinal
        ) => _inner.GetFloat(ordinal);

        public override Guid GetGuid(
            int ordinal
        ) => _inner.GetGuid(ordinal);

        public override short GetInt16(
            int ordinal
        ) => _inner.GetInt16(ordinal);

        public override int GetInt32(
            int ordinal
        ) => _inner.GetInt32(ordinal);

        public override long GetInt64(
            int ordinal
        ) => _inner.GetInt64(ordinal);

        public override string GetName(
            int ordinal
        ) => _inner.GetName(ordinal);

        public override int GetOrdinal(
            string name
        ) => _inner.GetOrdinal(name);

        public override string GetString(
            int ordinal
        ) => throw new InvalidOperationException("Fabricated wrapper value.");

        public override object GetValue(
            int ordinal
        ) => throw new InvalidOperationException("Fabricated wrapper value.");

        public override int GetValues(
            object[] values
        ) => throw new InvalidOperationException("Fabricated wrapper value.");

        public override bool IsDBNull(
            int ordinal
        ) => _inner.IsDBNull(ordinal);

        public override IEnumerator GetEnumerator() => ((IEnumerable)_inner).GetEnumerator();

        public override async ValueTask DisposeAsync()
        {
            try
            {
                _observation.Disposed = true;
                await _inner.DisposeAsync();

                if (_disposalFailure is not null)
                {
                    throw _disposalFailure;
                }
            }
            finally
            {
                await base.DisposeAsync();
            }
        }
    }
}
