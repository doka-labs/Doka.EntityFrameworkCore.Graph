namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises real Host proof-owner locks and separate ordinary/current observations.</summary>
public sealed class GraphHostDomainProtectionTests
{
    private static readonly string[] s_expectedStringOnoff10 = ["ON", "OFF", "1", "0"];
    private static readonly bool[] s_expectedBoolTrueFalse = [true, false];
    private static readonly bool[] s_expectedBoolTrueFalseFalseTrue = [true, false, false, true];

    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    /// <summary>Uses shared Testcontainers servers with a separate owned database for every case.</summary>
    /// <param name="fixture">The native database fixture.</param>
    /// <param name="output">Captures exact native session facts without connection options.</param>
    public GraphHostDomainProtectionTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Provides exact envelope rejection cases on every selected native profile.</summary>
    public static TheoryData<string, string> EnvelopeCases
    {
        get
        {
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var cases = new[]
            {
                "widen",
                "replacement",
                "foreign-context",
                "after-effect",
                "caller-mutation",
            };

            var result = new TheoryData<string, string>();

            foreach (var targetValue in targets)
            {
                foreach (var caseValue in cases)
                {
                    result.Add(targetValue.Alias, caseValue);
                }
            }

            return result;
        }
    }

    /// <summary>Lists every existing selected private-component composition without inventing initialization.</summary>
    public static TheoryData<string, string> PrivateOwnerCases
    {
        get
        {
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var modes = new[]
            {
                "mixed",
                "mixed-reverse",
                "mixed-global",
                "mixed-global-reverse",
                "private",
                "private-split",
                "global",
                "fixed",
            };

            var result = new TheoryData<string, string>();

            foreach (var targetValue in targets)
            {
                foreach (var modeValue in modes)
                {
                    result.Add(targetValue.Alias, modeValue);
                }
            }

            return result;
        }
    }

    /// <summary>Compares all-mapped domain coordinates with an explicitly selected literal source branch.</summary>
    public static TheoryData<string, bool> CompositeCases
    {
        get
        {
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var result = new TheoryData<string, bool>();

            foreach (var targetValue in targets)
            {
                result.Add(targetValue.Alias, false);
                result.Add(targetValue.Alias, true);
            }

            return result;
        }
    }

    /// <summary>Changes real consumed facets while retaining the existing named native index shape.</summary>
    public static TheoryData<string, string> FacetDriftCases
    {
        get
        {
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var changes = new[]
            {
                "owner-sign",
                "owner-width",
                "dependency-width",
                "dependency-null",
                "missing",
            };

            var result = new TheoryData<string, string>();

            foreach (var targetValue in targets)
            {
                foreach (var changeValue in changes)
                {
                    result.Add(targetValue.Alias, changeValue);
                }
            }

            return result;
        }
    }

    /// <summary>Provides inherited and explicit Host snapshot profiles without changing Graph defaults.</summary>
    public static TheoryData<string, string> SnapshotCases
    {
        get
        {
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var profiles = new[] { "inherited-stale", "on-stale", "off-stale", "on-unchanged" };
            var result = new TheoryData<string, string>();

            foreach (var targetValue in targets)
            {
                foreach (var profileValue in profiles)
                {
                    result.Add(targetValue.Alias, profileValue);
                }
            }

            return result;
        }
    }

    /// <summary>Separates real cleanup-only failures from supplied-token cancellation after native dispatch.</summary>
    public static TheoryData<string, bool> CatalogFaultCases
    {
        get
        {
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var result = new TheoryData<string, bool>();

            foreach (var targetValue in targets)
            {
                result.Add(targetValue.Alias, false);
                result.Add(targetValue.Alias, true);
            }

            return result;
        }
    }

    /// <summary>Exercises bounded participation subsets and adversarial later-subset failures.</summary>
    public static TheoryData<string, string> ParticipationChunkCases
    {
        get
        {
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var modes = new[] { "none", "later-fault", "anchor-change" };
            var result = new TheoryData<string, string>();

            foreach (var targetValue in targets)
            {
                foreach (var modeValue in modes)
                {
                    result.Add(targetValue.Alias, modeValue);
                }
            }

            return result;
        }
    }

    /// <summary>Exercises the actual catalog, current-owner and dependency-range reader owners.</summary>
    public static TheoryData<string, string> ReaderStageCases
    {
        get
        {
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var stages = new[] { "catalog", "owner", "range" };
            var result = new TheoryData<string, string>();

            foreach (var targetValue in targets)
            {
                foreach (var stageValue in stages)
                {
                    result.Add(targetValue.Alias, stageValue);
                }
            }

            return result;
        }
    }

    /// <summary>Uses real native execution before independently faulting each owned resource.</summary>
    public static TheoryData<string, string> FinalProbeFaultCases
    {
        get
        {
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var stages = new[] { "read-reader-command", "reader-command", "command" };
            var result = new TheoryData<string, string>();

            foreach (var targetValue in targets)
            {
                foreach (var stageValue in stages)
                {
                    result.Add(targetValue.Alias, stageValue);
                }
            }

            return result;
        }
    }

    /// <summary>Contrasts real pre-marker InnoDB participation with no prior table read.</summary>
    public static TheoryData<string, bool> RollbackParticipantCases
    {
        get
        {
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var result = new TheoryData<string, bool>();

            foreach (var targetValue in targets)
            {
                result.Add(targetValue.Alias, false);
                result.Add(targetValue.Alias, true);
            }

            return result;
        }
    }

    /// <summary>Exercises both actual native parsers under their original session or mutation cleanup owner.</summary>
    public static TheoryData<string, string, bool, bool> RuntimeReaderCases
    {
        get
        {
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var stages = new[] { "facts", "engine" };
            var result = new TheoryData<string, string, bool, bool>();

            foreach (var targetValue in targets)
            {
                foreach (var stageValue in stages)
                {
                    result.Add(targetValue.Alias, stageValue, false, false);
                    result.Add(targetValue.Alias, stageValue, false, true);
                    result.Add(targetValue.Alias, stageValue, true, false);
                    result.Add(targetValue.Alias, stageValue, true, true);
                }
            }

            return result;
        }
    }

    /// <summary>Exercises captured ordinary headers with finite, canceled and multi-subset membership reads.</summary>
    public static TheoryData<string, string> CapturedParticipationCases
    {
        get
        {
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var modes = new[] { "ordinary", "anchor-change", "cancel", "large" };
            var result = new TheoryData<string, string>();

            foreach (var targetValue in targets)
            {
                foreach (var modeValue in modes)
                {
                    result.Add(targetValue.Alias, modeValue);
                }
            }

            return result;
        }
    }

    /// <summary>Rejects another protection, another source definition, and ended result ownership.</summary>
    public static TheoryData<string, string> ParticipationOwnershipCases
    {
        get
        {
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var modes = new[] { "foreign-witness", "foreign-source", "released" };
            var result = new TheoryData<string, string>();

            foreach (var targetValue in targets)
            {
                foreach (var modeValue in modes)
                {
                    result.Add(targetValue.Alias, modeValue);
                }
            }

            return result;
        }
    }

    /// <summary>Separates successful B/C observations from the native whole-transaction stale-snapshot abort.</summary>
    [Theory]
    [MemberData(nameof(SnapshotCases))]
    public async Task AcquireAsync_SnapshotAndCurrentOwner_FollowTheActualExplicitHostIsolationProfile(
        string target,
        string profile
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);

        if (profile is not "inherited-stale")
        {
            // WHY: Only this owned fixture selects its explicit Host profile, before BEGIN.
            // Product Graph code never changes the caller's native isolation/session defaults.
            await MySqlTestSessionFacts.ApplySnapshotProfileAsync(
                context,
                profile is not "off-stale",
                cancellationToken);
        }

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var hostIsolation = host.GetDbTransaction()
            .IsolationLevel;

        var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        await using (var command = context
            .Database
            .GetDbConnection()
            .CreateCommand())
        {
            command.Transaction = host.GetDbTransaction();
            command.CommandText = """
            SHOW VARIABLES
            WHERE Variable_name IN ('innodb_snapshot_isolation','transaction_isolation','tx_isolation')
            """;

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            while (await reader.ReadAsync(cancellationToken))
            {
                variables.Add(reader.GetString(0), reader.GetString(1));
                _output.WriteLine("Native session {0}={1}", reader.GetString(0), reader.GetString(1));
            }
        }

        var nativeSnapshot = variables.GetValueOrDefault("innodb_snapshot_isolation");
        var snapshotIsolation = nativeSnapshot is "ON" or "1";
        var changed = profile is not "on-unchanged";
        var snapshotRevision = await context
            .Set<Owner>()
            .Where(row => row.Id == 7)
            .Select(row => row.Revision)
            .SingleAsync(cancellationToken);

        if (changed)
        {
            await using var writer = database.CreateContext();
            await writer.Database.ExecuteSqlRawAsync(
                "UPDATE `HostProofOwners` SET `Revision` = 1 WHERE `Id` = 7",
                cancellationToken);

            await writer.Database.ExecuteSqlRawAsync(
                "INSERT INTO `HostProofRules` (`Id`,`DomainId`,`NodeId`,`Enabled`) VALUES (101,7,11,1)",
                cancellationToken);
        }

        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var observation = database.Probe.Observe();
        MySqlGraphHostDomainProtection? protection = null;
        object? snapshot = null;
        object? current = null;
        bool? snapshotParticipation = null;

        // Act
        var primary = await Record.ExceptionAsync(async () =>
        {
            protection = await MySqlGraphHostDomainProtection.AcquireAsync(
                scope,
                [Request(binding)],
                cancellationToken);
        });

        if (primary is not null)
        {
            await scope.CompensateAsync(primary, cancellationToken);
        }
        else if (protection is not null)
        {
            var witness = protection.Witnesses[0];
            snapshot = witness.SnapshotVersion;
            current = witness.CurrentVersion;
            snapshotParticipation = witness.SnapshotParticipation[0];
            protection.Validate();
            await scope.CompleteAsync(cancellationToken);
        }

        var gatesReleasedBeforeDisposal = facts.GatesReleased;
        var cleanup = facts.CleanupFailures.ToArray();
        var anchored = database
            .Probe
            .Commands
            .Where(command => command.Sql.Contains("EXISTS", StringComparison.Ordinal)
                && command.Sql.Contains("HostProofOwners", StringComparison.Ordinal)
                && !command.Sql.Contains("FOR UPDATE", StringComparison.Ordinal))
            .ToArray();

        protection?.Dispose();

        // WHY: The Act phase deliberately closes scope before _output.WriteLine( and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        _output.WriteLine(
            "Profile={0}; primary={1}; native={2}; finalActive={3}; cleanupCount={4}",
            profile,
            primary?.GetType()
                .Name
            ?? "none",
            primary is MySqlException native
                ? native.Number.ToString(CultureInfo.InvariantCulture)
                : "none",
            facts.FinalTransactionActive?.ToString() ?? "unknown",
            cleanup.Length);

        // Assert
        Assert.Equal(database.Target.IsMariaDb, nativeSnapshot is not null);

        if (nativeSnapshot is not null)
        {
            Assert.Contains(nativeSnapshot, s_expectedStringOnoff10);
        }

        Assert.Equal(IsolationLevel.RepeatableRead, hostIsolation);
        Assert.Equal(0L, snapshotRevision);
        Assert.False(gatesReleasedBeforeDisposal);
        Assert.True(facts.GatesReleased);
        Assert.Equal<Exception>(cleanup, facts.CleanupFailures);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);

        if (profile is not "inherited-stale")
        {
            Assert.Equal(database.Target.IsMariaDb && profile is not "off-stale", snapshotIsolation);
        }

        if (snapshotIsolation && changed)
        {
            Assert.Equal(
                1020,
                Assert.IsType<MySqlException>(primary)
                    .Number);

            Assert.Same(primary, facts.PrimaryFailure);
            Assert.Null(protection);
            Assert.Null(snapshot);
            Assert.Null(current);
            Assert.Empty(anchored);
            Assert.False(facts.FinalTransactionActive);
            Assert.True(facts.FinalIdentityVerified);
            Assert.True(facts.CloseCompleted);
            Assert.False(facts.ProtectionEstablished);
            Assert.False(facts.MarkerCreationAttempted);
            Assert.False(facts.MarkerCreated);
            Assert.False(facts.MarkerRolledBack);
            Assert.False(facts.MarkerReleased);
            Assert.False(facts.HasQualifiedRollbackMarker);
            Assert.Empty(cleanup);
        }
        else
        {
            Assert.Null(primary);
            Assert.NotNull(protection);
            Assert.Equal(0L, snapshot);
            Assert.Equal(
                changed
                    ? 1L
                    : 0L,
                current);

            Assert.False(snapshotParticipation);
            Assert.Single(anchored);
            Assert.True(facts.FinalTransactionActive);
            Assert.Empty(cleanup);
        }
    }

    /// <summary>Does not confuse an ordinary read of prior own writes with a historical completeness proof.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_OrdinarySnapshot_ObservesOwnPriorWritesWithoutMintingAHistoryCertificate(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            "UPDATE `HostProofOwners` SET `Revision` = 2 WHERE `Id` = 7",
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);

        // Act
        using var protection = await MySqlGraphHostDomainProtection.AcquireAsync(
            scope,
            [Request(binding)],
            cancellationToken);

        var snapshot = protection.Witnesses[0].SnapshotVersion;
        var current = protection.Witnesses[0].CurrentVersion;
        await scope.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(2L, snapshot);
        Assert.Equal(2L, current);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.Null(facts.PrimaryFailure);
    }

    /// <summary>Proves the empty declared dependency range with real second-connection insertion attempts.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_EmptyDependencyRange_BlocksItsInsertWhileADisjointDomainCanProceed(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection = await MySqlGraphHostDomainProtection.AcquireAsync(
            scope,
            [Request(binding)],
            cancellationToken);

        await using var writerContext = database.CreateContext();

        // WHY: An opened native connection redacts credentials. The fixture's unopened
        // context retains its owned connection options without exposing or reconstructing secrets.
        await using var writer = new MySqlConnection(
            writerContext.Database.GetDbConnection()
                .ConnectionString);

        await writer.OpenAsync(cancellationToken);
        await ExecuteAsync(writer, "SET SESSION innodb_lock_wait_timeout = 1", cancellationToken);
        const string blockedInsert = "INSERT INTO `HostProofBarriers` (`Id`,`DomainId`) VALUES (701,7)";

        // Act
        var blocked = await Record.ExceptionAsync(async () =>
            await ExecuteAsync(writer, blockedInsert, cancellationToken));

        var independent = await ExecuteAsync(
            writer,
            "INSERT INTO `HostProofBarriers` (`Id`,`DomainId`) VALUES (901,9)",
            cancellationToken);

        await scope.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes scope before await host.CommitAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await host.CommitAsync(cancellationToken);
        var released = await ExecuteAsync(writer, blockedInsert, cancellationToken);

        // Assert
        Assert.Equal(
            1205,
            Assert.IsType<MySqlException>(blocked)
                .Number);

        Assert.Equal(1, independent);
        Assert.Equal(1, released);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.FinalIdentityVerified);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Retains separate definitions on one real frame while preserving the original Local binding.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task BindHostDefinitions_FiniteDefinitionEnvelope_ReusesSubsetsWithoutChangingThePrimaryBinding(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var primary = GraphBinding.Create(context, typeof(HostGraph));
        var secondary = GraphBinding.Create(context, typeof(OtherHostGraph));
        var execution = new GraphExecutionScope(primary.QueryOptions, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(primary, execution, facts, cancellationToken);

        // Act
        scope.BindHostDefinitions([primary, secondary]);
        using var protection = await MySqlGraphHostDomainProtection.AcquireAsync(
            scope,
            [Request(primary), Request(secondary)],
            cancellationToken);

        scope.BindHostDefinitions([secondary]);
        scope.RequireHostBinding(primary);
        scope.RequireHostBinding(secondary);
        var versions = protection
            .Witnesses
            .Select(witness => witness.CurrentVersion)
            .ToArray();

        await scope.CompleteAsync(cancellationToken);

        // Assert
        Assert.Same(primary, scope.Binding);
        Assert.Equal([0L, 0L], versions);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.MarkerReleased);
    }

    /// <summary>Rejects widening, equivalent replacements, foreign contexts and capture after effects.</summary>
    [Theory]
    [MemberData(nameof(EnvelopeCases))]
    public async Task BindHostDefinitions_DefinitionEnvelope_RejectsUnadmittedBindingsAndLateCapture(
        string target,
        string scenario
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var foreign = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var primary = GraphBinding.Create(context, typeof(HostGraph));
        var secondary = GraphBinding.Create(context, typeof(OtherHostGraph));
        var replacement = GraphBinding.Create(context, typeof(HostGraph));
        var other = GraphBinding.Create(foreign, typeof(HostGraph));
        var execution = new GraphExecutionScope(primary.QueryOptions, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(primary, execution, facts, cancellationToken);
        var callerOwned = new[] { primary };
        var effectBoundaryRows = 0;

        if (scenario is "after-effect")
        {
            // WHY: Reach the envelope's late-capture guard after a genuine native protection
            // read. An unqualified effect is rejected earlier by the shared marker boundary.
            var metadata = context.Model.FindEntityType(typeof(Owner))
                ?? throw new InvalidOperationException("The actual Host proof-owner model is absent.");

            var table = new MySqlGraphMutationTable(metadata, context.GetService<ISqlGenerationHelper>());
            var values = new Dictionary<IProperty, object?> { [table.Property(nameof(Owner.Id))] = 7L };
            await using var read = await MySqlGraphNativeProtectionRead.OpenAsync(
                scope,
                table,
                null,
                values,
                "PRIMARY",
                MySqlGraphWriterLock.Update,
                cancellationToken);

            while (await read.Reader.ReadAsync(cancellationToken))
            {
                effectBoundaryRows++;
            }

            // WHY: Release read before the following parent proof/frame finalization (await
            // read.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
            // completion/accounting boundary.
            // ReSharper disable once DisposeOnUsingVariable
            await read.DisposeAsync();
            await read.CompleteAsync(cancellationToken);
        }

        // Act
        var failure = Record.Exception(() =>
        {
            switch (scenario)
            {
                case "widen":
                    // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    scope.BindHostDefinitions(callerOwned);

                    // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    scope.BindHostDefinitions([primary, secondary]);
                    break;
                case "replacement":
                    // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    scope.BindHostDefinitions(callerOwned);

                    // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    scope.RequireHostBinding(replacement);
                    break;
                case "foreign-context":
                    // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    scope.BindHostDefinitions([other]);
                    break;
                case "after-effect":
                    // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    scope.Boundary.RecordPossibleEffect();

                    // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    scope.BindHostDefinitions(callerOwned);
                    break;
                case "caller-mutation":
                    // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    scope.BindHostDefinitions(callerOwned);
                    callerOwned[0] = replacement;

                    // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    scope.RequireHostBinding(primary);

                    // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    scope.RequireHostBinding(replacement);
                    break;
                default:
                    throw new ArgumentException("Unknown envelope rejection case.", nameof(scenario));
            }
        });

        await scope.CompleteAsync(cancellationToken);

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
        Assert.Same(primary, scope.Binding);
        Assert.Equal(scenario == "after-effect", facts.EffectsMayHaveDispatched);
        Assert.Equal(
            scenario is "after-effect"
                ? 1
                : 0,
            effectBoundaryRows);

        Assert.Equal(scenario is "after-effect", facts.HasQualifiedRollbackMarker);
        Assert.Empty(facts.CleanupFailures);
    }

    /// <summary>Expires both the handle and already borrowed witnesses after native marker compensation.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CompensateAsync_CompensatedScope_CannotReuseAPreviouslyBorrowedWitness(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection = await MySqlGraphHostDomainProtection.AcquireAsync(
            scope,
            [Request(binding)],
            cancellationToken);

        var witness = protection.Witnesses[0];
        var primary = new InvalidOperationException("The Host callback failed.");

        // Act
        await scope.CompensateAsync(primary, cancellationToken);
        var handleFailure = Record.Exception(protection.Validate);
        var valueFailure = Record.Exception(() => witness.CurrentVersion);

        // WHY: The explicit release of scope creates the expired/released-owner state tested by the following
        // operation (Assert.IsType<InvalidOperationException>(handleFailure);); automatic scope cleanup occurs too
        // late.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();

        // Assert
        Assert.IsType<InvalidOperationException>(handleFailure);
        Assert.IsType<InvalidOperationException>(valueFailure);
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.FinalTransactionActive);
        Assert.Empty(facts.CleanupFailures);
    }

    /// <summary>Rejects weaker native isolation before treating an empty result as protected absence.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_ReadCommitted_DoesNotQualifyTheNativeEmptyRangeBarrier(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var protection = await MySqlGraphHostDomainProtection.AcquireAsync(
                scope,
                [Request(binding)],
                cancellationToken);
        });

        await scope.CompensateAsync(
            failure ?? new InvalidOperationException("Expected native rejection."),
            cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Same(failure, facts.PrimaryFailure);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.False(facts.ProtectionEstablished);
        Assert.False(facts.MarkerCreationAttempted);
        Assert.False(facts.MarkerCreated);
        Assert.False(facts.MarkerRolledBack);
        Assert.False(facts.MarkerReleased);
        Assert.False(facts.HasQualifiedRollbackMarker);
        Assert.True(facts.FinalTransactionActive);
        Assert.True(facts.FinalIdentityVerified);
        Assert.Empty(facts.CleanupFailures);
    }

    /// <summary>Does not initialize missing mapped proof owners as a side effect of reading.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_MissingProofOwner_IsAnInvariantFailureAndNeverReadRepair(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var protection = await MySqlGraphHostDomainProtection.AcquireAsync(
                scope,
                [Request(binding, 404)],
                cancellationToken);
        });

        await scope.CompensateAsync(
            failure ?? new InvalidOperationException("Expected missing owner."),
            cancellationToken);

        // WHY: The Act phase deliberately closes scope before var missing = await context and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var missing = await context
            .Set<Owner>()
            .AnyAsync(row => row.Id == 404, cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.False(missing);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.Empty(facts.CleanupFailures);
    }

    /// <summary>Preserves the correlation of every mapped coordinate when protecting multiple domains.</summary>
    [Theory]
    [MemberData(nameof(CompositeCases))]
    public async Task AcquireAsync_CompositeDomains_KeepFullTuplesAndIndependentConsumedLocators(
        string target,
        bool literal
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureComposite(model, literal),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        // WHY: The literal tenant projection requires an actual owner Id alternate key. Keep
        // that branch legal while the mapped branch retains equal Ids across distinct tenants.
        var secondId = literal
            ? 9L
            : 7L;

        var secondDomain = new Domain(2, secondId);

        await using (var seed = database.CreateContext())
        {
            await using var connection = new MySqlConnection(
                seed.Database.GetDbConnection()
                    .ConnectionString);

            await connection.OpenAsync(cancellationToken);
            await ExecuteAsync(
                connection,
                $$"""
                INSERT INTO `CompositeOwners` (`TenantId`,`Id`,`Revision`,`Incarnation`)
                VALUES
                (1,7,17,UNHEX('01010101010101010101010101010101')),(2,
                {{secondId.ToString(CultureInfo.InvariantCulture)}},27,
                UNHEX('02020202020202020202020202020202')),(1,8,18,
                UNHEX('03030303030303030303030303030303'))
                """,
                cancellationToken);

            await ExecuteAsync(
                connection,
                $$"""
                INSERT INTO `CompositeNodes` (`Id`,`TenantId`,`GraphId`,`Enabled`)
                VALUES (11,1,7,1),(21,2,7,{{(literal
                    ? "1)"
                    : "0)")}}
                """,
                cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(CompositeGraph));
        var proof = binding.Descriptor.HostReadProofs.Single();
        var source = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode);
        var requests = new[]
        {
            new MySqlGraphHostDomainProtection.DomainRequest(
                binding,
                proof,
                GraphInstanceKey.Of(new Domain(1, 7)),
                [new MySqlGraphHostDomainProtection.SourceAddress(source, [11L])]),
            new MySqlGraphHostDomainProtection.DomainRequest(
                binding,
                proof,
                GraphInstanceKey.Of(secondDomain),
                [new MySqlGraphHostDomainProtection.SourceAddress(source, [21L])]),
        };

        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);

        // Act
        using var protection = await MySqlGraphHostDomainProtection.AcquireAsync(scope, requests, cancellationToken);
        var versions = protection
            .Witnesses
            .Select(witness => witness.CurrentVersion)
            .ToArray();

        var participation = protection
            .Witnesses
            .Select(witness => witness.SnapshotParticipation[0])
            .ToArray();

        var domains = protection
            .Witnesses
            .Select(witness => witness.Request.DomainKey.UntypedValue)
            .ToArray();

        await scope.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal([17L, 27L], versions);
        Assert.Equal(s_expectedBoolTrueFalse, participation);
        Assert.Equal([new Domain(1, 7), secondDomain], domains);
        Assert.Equal(literal, source.GraphKey is { Components: var components } && components[0].Literal is not null);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Resolves each actual private address but refuses to invent its missing initialized lifetime.</summary>
    [Theory]
    [MemberData(nameof(PrivateOwnerCases))]
    public async Task AcquireAsync_EveryPrivateComponent_FormRequiresRealInitializationAndNeverRepairsOnRead(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigurePrivate(model, mode),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();

        await using (var connection = new MySqlConnection(
            context.Database.GetDbConnection()
                .ConnectionString))
        {
            await connection.OpenAsync(cancellationToken);
            await ExecuteAsync(
                connection,
                """
                INSERT INTO `HostProofOwners` (`Id`,`Revision`,`Incarnation`)
                VALUES (7,0,UNHEX('01010101010101010101010101010101'))
                """,
                cancellationToken);

            await ExecuteAsync(
                connection,
                "INSERT INTO `HostProofNodes` (`Id`,`DomainId`) VALUES (11,7)",
                cancellationToken);
        }

        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(PrivateHostGraph));
        var proof = binding.Descriptor.HostReadProofs.Single();
        var privateOwners = new[] { proof.VersionOwner, proof.IncarnationOwner }
            .OfType<GraphHostReadProofComponentDescriptor>()
            .Where(component => component.PrivateProofs is not null)
            .Select(component => GraphConstraintReconciler.ProofEntityName(
                binding.Descriptor.Identity,
                component.SourcePath))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var protection = await MySqlGraphHostDomainProtection.AcquireAsync(
                scope,
                [Request(binding)],
                cancellationToken);
        });

        await scope.CompensateAsync(
            failure ?? new InvalidOperationException("Expected uninitialized storage."),
            cancellationToken);

        // WHY: The Act phase deliberately closes scope before var counts = new int[privateOwners.Length]; and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var counts = new int[privateOwners.Length];

        for (var index = 0; index < privateOwners.Length; index++)
        {
            var metadata = context.Model.FindEntityType(privateOwners[index])
                ?? throw new InvalidOperationException("The selected private owner is absent from the actual model.");

            var root = MySqlGraphSourceQuery.Root(context, metadata);
            var row = Expression.Parameter(root.ElementType, "owner");
            counts[index] = await MySqlGraphSourceQuery
                .Select<int>(
                    root,
                    Expression.Lambda(Expression.Constant(1), row))
                .CountAsync(cancellationToken);
        }

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.NotEmpty(privateOwners);
        Assert.All(counts, count => Assert.Equal(0, count));
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.MarkerRolledBack);
        Assert.Empty(facts.CleanupFailures);
    }

    /// <summary>Rejects a changed physical declaration before returning any usable domain observation.</summary>
    [Theory]
    [MemberData(nameof(FacetDriftCases))]
    public async Task AcquireAsync_ActualConsumedColumnDrift_IsRejectedBeforeAWitnessOrPrivateEffect(
        string target,
        string change
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        var sql = change switch
        {
            "owner-sign" => "ALTER TABLE `HostProofOwners` MODIFY `Revision` BIGINT UNSIGNED NOT NULL",
            "owner-width" => "ALTER TABLE `HostProofOwners` MODIFY `Incarnation` BINARY(17) NOT NULL",
            "dependency-width" => "ALTER TABLE `HostProofBarriers` MODIFY `DomainId` SMALLINT NOT NULL",
            "dependency-null" => "ALTER TABLE `HostProofBarriers` MODIFY `DomainId` BIGINT NULL",
            "missing" => "ALTER TABLE `HostProofBarriers` DROP COLUMN `DomainId`",
            _ => throw new ArgumentException("Unknown native facet drift case.", nameof(change)),
        };

        await context.Database.ExecuteSqlRawAsync(sql, cancellationToken);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var protection = await MySqlGraphHostDomainProtection.AcquireAsync(
                scope,
                [Request(binding)],
                cancellationToken);
        });

        await scope.CompensateAsync(
            failure ?? new InvalidOperationException("Expected physical facet rejection."),
            cancellationToken);

        var proofReads = database
            .Probe
            .Commands
            .Where(command =>
                command.Sql.StartsWith("SELECT `Revision`", StringComparison.Ordinal)
                || command.Sql.StartsWith("SELECT `Incarnation`", StringComparison.Ordinal)
                || command.Sql.StartsWith("SELECT `Id`, `Revision`", StringComparison.Ordinal)
                || command.Sql.StartsWith("SELECT `Id`, `Incarnation`", StringComparison.Ordinal))
            .ToArray();

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Same(failure, facts.PrimaryFailure);
        Assert.Empty(proofReads);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.False(facts.ProtectionEstablished);
        Assert.False(facts.MarkerCreationAttempted);
        Assert.False(facts.MarkerCreated);
        Assert.False(facts.MarkerRolledBack);
        Assert.False(facts.MarkerReleased);
        Assert.False(facts.HasQualifiedRollbackMarker);
        Assert.True(facts.FinalTransactionActive);
        Assert.True(facts.FinalIdentityVerified);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Uses genuine catalog values while preserving its Host cleanup owner and actual cancellation.</summary>
    [Theory]
    [MemberData(nameof(CatalogFaultCases))]
    public async Task AcquireAsync_CatalogNativeProjection_IgnoresManagedReadsAndPreservesRealCleanupFailures(
        string target,
        bool cancel
    )
    {
        // Arrange
        var cleanupCancellationToken = TestContext.Current.CancellationToken;
        using var provided = CancellationTokenSource.CreateLinkedTokenSource(cleanupCancellationToken);
        var cancellationToken = provided.Token;
        await using var database = await CreateDatabaseAsync(target, cleanupCancellationToken);
        var managedReadFailure = new InvalidOperationException("A managed wrapper cannot supply catalog values.");
        var cleanupFailure = new IOException("Injected independent catalog reader disposal failure.");
        var fault = new CatalogReaderFault(
            managedReadFailure,
            cleanupFailure,
            cancelAfterNativeRead: cancel
                ? provided
                : null);

        await using var context = database.CreateContext(interceptor: fault);
        await using var host = await context.Database.BeginTransactionAsync(cleanupCancellationToken);
        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        fault.Armed = true;
        MySqlGraphHostDomainProtection? protection = null;

        // Act
        var primary = await Record.ExceptionAsync(async () =>
        {
            protection = await MySqlGraphHostDomainProtection.AcquireAsync(
                scope,
                [Request(binding)],
                cancellationToken);
        });

        var recorded = facts.CleanupFailures.ToArray();
        await scope.CompensateAsync(
            primary ?? new InvalidOperationException("Expected actual catalog failure."),
            cleanupCancellationToken);

        // WHY: The Act phase deliberately closes scope before await using var probe = context and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await using var probe = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        probe.Transaction = host.GetDbTransaction();
        probe.CommandText = "SELECT 1";
        var native = await probe.ExecuteScalarAsync(cleanupCancellationToken);

        // Assert
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.NotSame(managedReadFailure, primary);
        Assert.Null(protection);
        Assert.True(fault.Reader is { InnerDisposed: true, ManagedReadCalls: 0 });
        Assert.Equal(cancel, provided.IsCancellationRequested);
        Assert.Equal(1, Convert.ToInt32(native, CultureInfo.InvariantCulture));
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.False(facts.ProtectionEstablished);
        Assert.False(facts.MarkerCreationAttempted);
        Assert.True(facts.FinalTransactionActive);
        Assert.True(facts.GatesReleased);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);

        if (cancel)
        {
            Assert.Equal(
                cancellationToken,
                Assert.IsType<OperationCanceledException>(primary, exactMatch: false)
                    .CancellationToken);

            Assert.Same(cleanupFailure, Assert.Single(recorded));
        }
        else
        {
            Assert.Same(cleanupFailure, primary);
            Assert.Empty(recorded);
        }
    }

    /// <summary>Publishes a complete bounded cohort or preserves failure without a partly merged witness.</summary>
    [Theory]
    [MemberData(nameof(ParticipationChunkCases))]
    public async Task AcquireAsync_ParticipationChunks_KeepEachProofAnchorAndNeverPublishPartialObservations(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        const int count = 70;
        var expected = new bool[count];
        var nodes = new StringBuilder("INSERT INTO `HostProofNodes` (`Id`,`DomainId`) VALUES ");
        var rules = new StringBuilder("INSERT INTO `HostProofRules` (`Id`,`DomainId`,`NodeId`,`Enabled`) VALUES ");

        for (var index = 0; index < count; index++)
        {
            if (index > 0)
            {
                nodes.Append(',');
            }

            nodes
                .Append('(')
                .Append(1000 + index)
                .Append(",7)");

            expected[index] = index % 2 == 0;

            if (expected[index])
            {
                if (index > 0)
                {
                    rules.Append(',');
                }

                rules
                    .Append('(')
                    .Append(2000 + index)
                    .Append(",7,")
                    .Append(1000 + index)
                    .Append(",1)");
            }
        }

        await using (var seed = database.CreateContext())
        await using (var connection = new MySqlConnection(
            seed.Database.GetDbConnection()
                .ConnectionString))
        {
            await connection.OpenAsync(cancellationToken);
            await ExecuteAsync(connection, nodes.ToString(), cancellationToken);
            await ExecuteAsync(connection, rules.ToString(), cancellationToken);
        }

        var fault = new ParticipationChunkFault(mode);
        await using var context = database.CreateContext(interceptor: fault);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var proof = binding.Descriptor.HostReadProofs.Single();
        var source = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode);
        var addresses = new MySqlGraphHostDomainProtection.SourceAddress[count];

        for (var index = 0; index < addresses.Length; index++)
        {
            addresses[index] = new MySqlGraphHostDomainProtection.SourceAddress(source, [1000L + index]);
        }

        var request = new MySqlGraphHostDomainProtection.DomainRequest(
            binding,
            proof,
            GraphInstanceKey.Of(7L),
            addresses);

        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        fault.RecordEffect = facts.RecordPossibleEffect;
        fault.Armed = true;
        MySqlGraphHostDomainProtection? protection = null;
        bool[]? participation = null;
        object? snapshot = null;
        object? current = null;

        // Act
        var primary = await Record.ExceptionAsync(async () =>
        {
            protection = await MySqlGraphHostDomainProtection.AcquireAsync(scope, [request], cancellationToken);
        });

        if (protection is not null)
        {
            participation = protection
                .Witnesses[0]
                .SnapshotParticipation

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();

            snapshot = protection.Witnesses[0].SnapshotVersion;
            current = protection.Witnesses[0].CurrentVersion;
            protection.Dispose();
        }

        if (primary is not null)
        {
            await scope.CompensateAsync(primary, cancellationToken);
        }
        else
        {
            await scope.CompleteAsync(cancellationToken);
        }

        // WHY: The Act phase deliberately closes scope before var restored = await context and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var restored = await context
            .Set<Owner>()
            .Where(row => row.Id == 7)
            .Select(row => row.Revision)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(2, fault.Snapshots);
        Assert.Equal(0L, restored);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(mode is "anchor-change", facts.EffectsMayHaveDispatched);

        if (mode is "none")
        {
            Assert.Null(primary);
            Assert.NotNull(protection);
            Assert.Equal(expected, Assert.IsType<bool[]>(participation));
            Assert.Equal(0L, snapshot);
            Assert.Equal(0L, current);
        }
        else
        {
            Assert.Null(protection);
            Assert.Null(participation);
            Assert.Same(primary, facts.PrimaryFailure);

            if (mode is "later-fault")
            {
                Assert.Same(fault.LaterFailure, primary);
            }
            else
            {
                Assert.Equal(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    Assert.IsType<GraphMutationRejectedException>(primary)
                        .Reason);

                Assert.True(facts.MarkerRolledBack);
            }
        }
    }

    /// <summary>Preserves native read failures when independent disposal fails before any witness.</summary>
    [Theory]
    [MemberData(nameof(ReaderStageCases))]
    public async Task AcquireAsync_DomainReadAnd_DisposeFaultsKeepTheOriginalPrimaryAndRecordOrderedCleanup(
        string target,
        string stage
    )
    {
        // Arrange
        var cleanupCancellationToken = TestContext.Current.CancellationToken;
        using var provided = CancellationTokenSource.CreateLinkedTokenSource(cleanupCancellationToken);
        var cancellationToken = provided.Token;
        await using var database = await CreateDatabaseAsync(target, cleanupCancellationToken);
        var readFailure = new InvalidOperationException("Injected catalog read failure.");
        var cleanupFailure = new IOException("Injected independent catalog reader disposal failure.");
        var prefix = stage switch
        {
            "catalog" => "SELECT r.positionId, c.COLUMN_TYPE",
            "owner" => "SELECT `Id`, `Revision` FROM `HostProofOwners`",
            "range" => "SELECT `Id` FROM `HostProofBarriers`",
            _ => throw new ArgumentException("Unknown native reader stage.", nameof(stage)),
        };

        var fault = new CatalogReaderFault(
            readFailure,
            cleanupFailure,
            prefix,
            cancelAfterNativeRead: stage is "range"
                ? provided
                : null);

        await using var context = database.CreateContext(interceptor: fault);
        await using var host = await context.Database.BeginTransactionAsync(cleanupCancellationToken);
        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        fault.Armed = true;
        MySqlGraphHostDomainProtection? protection = null;

        // Act
        var primary = await Record.ExceptionAsync(async () =>
        {
            protection = await MySqlGraphHostDomainProtection.AcquireAsync(
                scope,
                [Request(binding)],
                cancellationToken);
        });

        var recorded = facts.CleanupFailures.ToArray();
        await scope.CompensateAsync(
            primary ?? new InvalidOperationException("Expected injected catalog failure."),
            cleanupCancellationToken);

        // WHY: The Act phase deliberately closes scope before await using var probe = context and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await using var probe = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        probe.Transaction = host.GetDbTransaction();
        probe.CommandText = "SELECT 1";
        var native = await probe.ExecuteScalarAsync(cleanupCancellationToken);

        // Assert
        // WHY: All three producers consume the genuine reader; only EF cleanup uses the wrapper.
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.NotSame(readFailure, primary);
        Assert.Equal(0, fault.Reader?.ManagedReadCalls);
        Assert.Equal(stage is "range", provided.IsCancellationRequested);

        if (stage is "range")
        {
            Assert.Equal(
                cancellationToken,
                Assert.IsType<OperationCanceledException>(primary, exactMatch: false)
                    .CancellationToken);

            Assert.Same(cleanupFailure, Assert.Single(recorded));
        }
        else
        {
            Assert.Same(cleanupFailure, primary);
            Assert.Empty(recorded);
        }

        Assert.Null(protection);
        Assert.True(fault.Reader is { InnerDisposed: true });
        Assert.Equal(1, Convert.ToInt32(native, CultureInfo.InvariantCulture));
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.GatesReleased);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Retains every actual probe failure while releasing both real native owners.</summary>
    [Theory]
    [MemberData(nameof(FinalProbeFaultCases))]
    public async Task
        TryReadFinalCleanupTransactionStateAsync_FinalHealth_PreservesReadAndOrderedReaderCommandCleanupFailures(
            string target,
            string stage
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var readFailure = stage is "read-reader-command"
            ? new InvalidOperationException("Injected final native probe read failure.")
            : null;

        var readerFailure = stage is not "command"
            ? new IOException("Injected final native reader disposal failure.")
            : null;

        var commandFailure = new IOException("Injected final native command disposal failure.");
        DbCommand native = scope.Lease.NativeConnection.CreateCommand();
        native.Transaction = scope.Lease.NativeTransaction;
        native.CommandText = GraphNativeTransactionOracle.HealthSql(scope.Lease);
        var command = new NativeFaultCommand(native, readFailure, readerFailure, commandFailure);
        var primary = new InvalidOperationException("Original unrelated mutation failure.");
        boundary.RecordPrimary(primary);

        // Act
        var observed = await MySqlGraphRuntimeFacts.TryReadFinalCleanupTransactionStateAsync(
            scope.Lease,
            boundary,
            command,
            cancellationToken);

        var ordered = boundary.CleanupFailures.ToArray();
        var state = await MySqlGraphRuntimeFacts.TryReadFinalCleanupTransactionStateAsync(
            scope.Lease,
            boundary,
            cancellationToken);

        await scope.CompensateAsync(primary, cancellationToken);

        // Assert
        Assert.Null(observed);
        Assert.Equal(
            readFailure switch
            {
                null => true switch
                {
                    _ when readerFailure is null => 1,
                    _ => 2,
                },
                _ => 3,
            },
            ordered.Length);

        Assert.Same(readFailure ?? (Exception?)readerFailure ?? commandFailure, ordered[0]);
        Assert.Same(commandFailure, ordered[^1]);

        if (readFailure is not null)
        {
            Assert.Same(readerFailure, ordered[1]);
        }

        Assert.True(command.Executed);
        Assert.True(command.InnerDisposed);
        Assert.True(command.Reader is { InnerDisposed: true });
        Assert.True(state is { Active: true });
        Assert.Equal(database.Name, state.Value.Database);
        Assert.Same(primary, boundary.PrimaryFailure);
        Assert.Equal(ordered, boundary.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Observes a real wrong route without weakening forward address validation.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteNonQueryAsync_FinalHealth_ReadsRawUSEOnTheSameTransactionBeforeRejectingItsAddress(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        var fault = new CatalogReaderFault(
            new InvalidOperationException("Unexpected EF health callback."),
            new IOException("Unexpected EF health reader cleanup."));

        await using var context = database.CreateContext(interceptor: fault);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var original = scope.Lease.NativeTransaction;
        var thread = scope.Lease.NativeConnection.ServerThread;
        await using var route = scope.Lease.NativeConnection.CreateCommand();
        route.Transaction = Assert.IsType<MySqlTransaction>(original);
        route.CommandText = "USE information_schema";
        fault.Prefix = GraphNativeTransactionOracle.HealthSql(scope.Lease);
        fault.Armed = true;

        // Act
        await route.ExecuteNonQueryAsync(cancellationToken);
        var state = await MySqlGraphRuntimeFacts.TryReadFinalCleanupTransactionStateAsync(
            scope.Lease,
            boundary,
            cancellationToken);

        var witness = await MySqlGraphMutationWitness.CaptureAsync(scope, cancellationToken)
            ?? throw new InvalidOperationException("The original native epoch has no usable cleanup witness.");

        // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var forward = Record.Exception(() => scope.Lease.ValidateNativeTransaction());
        route.CommandText = $$"""USE `{{database.Name}}`""";
        await route.ExecuteNonQueryAsync(cancellationToken);
        fault.Armed = false;
        await scope.CompensateAsync(new InvalidOperationException("End real routing control."), cancellationToken);

        // Assert
        Assert.True(state is { Active: true });
        Assert.Equal("information_schema", state.Value.Database);
        Assert.True(witness.Active);
        Assert.NotNull(witness.AddressFailure);
        Assert.Same(original, scope.Lease.NativeTransaction);
        Assert.Same(original, host.GetDbTransaction());
        Assert.Equal(thread, scope.Lease.NativeConnection.ServerThread);
        Assert.IsType<GraphQueryException>(forward);
        Assert.Null(fault.Reader);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Rejects an officially ended original transaction even if its EF wrapper still references it.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task
        TryReadFinalCleanupTransactionStateAsync_FinalHealth_DoesNotReuseAnOfficiallyRolledBackNativeTransaction(
            string target
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var original = Assert.IsType<MySqlTransaction>(scope.Lease.NativeTransaction);
        var primary = new InvalidOperationException("Original mutation failure before native rollback.");
        boundary.RecordPrimary(primary);
        await original.RollbackAsync(cancellationToken);

        // Act
        var observed = await MySqlGraphRuntimeFacts.TryReadFinalCleanupTransactionStateAsync(
            scope.Lease,
            boundary,
            cancellationToken);

        var recorded = boundary.CleanupFailures.ToArray();
        await scope.CompensateAsync(primary, cancellationToken);

        // Assert
        Assert.Null(observed);
        Assert.IsType<GraphQueryException>(Assert.Single(recorded));
        Assert.Same(primary, boundary.PrimaryFailure);
        Assert.Same(original, host.GetDbTransaction());
        Assert.Null(original.Connection);
        Assert.False(boundary.FinalIdentityVerified);
        Assert.NotEmpty(boundary.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Reconciles actual existing locks after marker rollback without reviving forward witnesses.</summary>
    [Theory]
    [MemberData(nameof(RollbackParticipantCases))]
    public async Task CompensateAsync_HostProtection_ReconcilesSameEpochLocksAfterActualMarkerRollback(
        string target,
        bool preMarkerRead
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        long? priorRevision = null;

        if (preMarkerRead)
        {
            // WHY: This is a real explicit Host InnoDB read before Graph creates its marker.
            // The contrasting case performs no table read before the otherwise identical scope.
            priorRevision = await context
                .Set<Owner>()
                .AsNoTracking()
                .Where(row => row.Id == 7)
                .Select(row => row.Revision)
                .SingleAsync(cancellationToken);
        }

        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var protection = await MySqlGraphHostDomainProtection.AcquireAsync(
            scope,
            [Request(binding)],
            cancellationToken);

        var forwardWitness = protection.Witnesses[0];
        var primary = new InvalidOperationException("Fail after locking existing Host domains.");
        await using var writerContext = database.CreateContext();
        await using var writer = new MySqlConnection(
            writerContext.Database.GetDbConnection()
                .ConnectionString);

        await writer.OpenAsync(cancellationToken);
        await ExecuteAsync(writer, "SET SESSION innodb_lock_wait_timeout = 1", cancellationToken);
        const string insert = "INSERT INTO `HostProofBarriers` (`Id`,`DomainId`) VALUES (702,7)";
        await using var rowProbe = writer.CreateCommand();
        rowProbe.CommandText = "SELECT `DomainId` FROM `HostProofBarriers` WHERE `Id` = 702";
        var before = await rowProbe.ExecuteScalarAsync(cancellationToken);

        // Act
        await scope.CompensateAsync(primary, cancellationToken);
        var witness = await MySqlGraphMutationWitness.CaptureAsync(scope, cancellationToken)
            ?? throw new InvalidOperationException("The original native epoch has no usable cleanup witness.");

        var result = await protection.ReconcileRollbackAsync(scope, boundary, witness, cancellationToken);

        // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var forward = Record.Exception(protection.Validate);
        var scalar = Record.Exception(() => _ = forwardWitness.CurrentVersion);
        var held = !boundary.GatesReleased;
        var blocked = await Record.ExceptionAsync(async () => await ExecuteAsync(writer, insert, cancellationToken));
        var afterFirst = await rowProbe.ExecuteScalarAsync(cancellationToken);

        // WHY: The Act phase deliberately closes protection and scope before await
        // host.CommitAsync(cancellationToken); and the subsequent native-state/cleanup assertions; the using
        // declaration remains a failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        protection.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await host.CommitAsync(cancellationToken);
        int? released = null;
        var releaseFailure = await Record.ExceptionAsync(async () =>
        {
            released = await ExecuteAsync(writer, insert, cancellationToken);
        });

        var afterRelease = await rowProbe.ExecuteScalarAsync(cancellationToken);
        _output.WriteLine(
            "Pre-marker InnoDB read={0}; actual revision=[{1}]",
            preMarkerRead,

            // WHY: The argument is a revision number or a text marker; '??' has no common type for them.
            // ReSharper disable once ReplaceConditionalExpressionWithNullCoalescing
            priorRevision is { } value
                ? value
                : "not read");

        _output.WriteLine(
            "Marker created={0}; rolledBack={1}; released={2}; row before=[{3}]; "
            + "after first=[{4}]; after Host release=[{5}]; first error={6}; final error={7}",
            boundary.MarkerCreated,
            boundary.MarkerRolledBack,
            boundary.MarkerReleased,
            before ?? "absent",
            afterFirst ?? "absent",
            afterRelease ?? "absent",
            blocked is MySqlException nativeFirst
                ? nativeFirst.Number
                : blocked?.GetType()
                    .Name
                ?? "none",
            releaseFailure is MySqlException nativeFinal
                ? nativeFinal.Number
                : releaseFailure?.GetType()
                    .Name
                ?? "none");

        // Assert
        Assert.Equal(MySqlGraphHostProtectionRollback.NativeLocksRetained, result);
        Assert.Equal(
            preMarkerRead
                ? 0L
                : null,
            priorRevision);

        Assert.True(boundary.MarkerCreated);
        Assert.True(boundary.MarkerRolledBack);
        Assert.True(boundary.MarkerReleased);
        Assert.True(held);
        Assert.Null(before);
        Assert.Null(afterFirst);
        Assert.Equal(
            1205,
            Assert.IsType<MySqlException>(blocked)
                .Number);

        Assert.Null(releaseFailure);
        Assert.Equal(1, released);
        Assert.Equal(7L, Convert.ToInt64(afterRelease, CultureInfo.InvariantCulture));
        Assert.True(witness.Active);
        Assert.Null(witness.AddressFailure);
        Assert.IsType<InvalidOperationException>(forward);
        Assert.IsType<ObjectDisposedException>(scalar);
        Assert.Same(primary, boundary.PrimaryFailure);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Preserves an actual compensation read failure together with independent reader disposal.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task
        TryReadCleanupTransactionStateAsync_CompensationHealth_RetainsOriginalReadBeforeIndependentReaderDisposal(
            string target
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        var readFailure = new InvalidOperationException("Injected compensation probe read failure.");
        var cleanupFailure = new IOException("Injected independent compensation reader disposal failure.");
        var fault = new CatalogReaderFault(readFailure, cleanupFailure);
        await using var context = database.CreateContext(interceptor: fault);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var primary = new InvalidOperationException("Original mutation primary.");
        boundary.RecordPrimary(primary);
        fault.Prefix = GraphNativeTransactionOracle.HealthSql(scope.Lease);
        fault.Armed = true;

        // Act
        var observed = await MySqlGraphRuntimeFacts.TryReadCleanupTransactionStateAsync(
            scope.Lease,
            boundary,
            cancellationToken);

        var causes = boundary.CleanupFailures.ToArray();
        fault.Armed = false;
        var state = await MySqlGraphRuntimeFacts.TryReadFinalCleanupTransactionStateAsync(
            scope.Lease,
            boundary,
            cancellationToken);

        await scope.CompensateAsync(primary, cancellationToken);

        // Assert
        Assert.Null(observed);
        Assert.Equal(2, causes.Length);
        Assert.Same(readFailure, causes[0]);
        Assert.Same(cleanupFailure, causes[1]);
        Assert.True(fault.Reader is { InnerDisposed: true });
        Assert.True(state is { Active: true });
        Assert.Equal(database.Name, state.Value.Database);
        Assert.Same(primary, boundary.PrimaryFailure);
        Assert.Equal(causes, boundary.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Does not declare protection restored before real marker rollback and release.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task
        ReconcileRollbackAsync_HostProtection_RejectsAnUncompensatedMarkerAndInvalidatesForwardObservations(
            string target
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var protection = await MySqlGraphHostDomainProtection.AcquireAsync(
            scope,
            [Request(binding)],
            cancellationToken);

        var witness = await MySqlGraphMutationWitness.CaptureAsync(scope, cancellationToken)
            ?? throw new InvalidOperationException("The original native epoch has no usable cleanup witness.");

        var forwardWitness = protection.Witnesses[0];

        // Act
        var result = await protection.ReconcileRollbackAsync(scope, boundary, witness, cancellationToken);

        // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var forward = Record.Exception(protection.Validate);
        var scalar = Record.Exception(() => _ = forwardWitness.CurrentVersion);
        var rolledBack = boundary.MarkerRolledBack;
        var released = boundary.MarkerReleased;
        await scope.CompensateAsync(
            new InvalidOperationException("End uncompensated-marker control."),
            cancellationToken);

        // Assert
        Assert.Equal(MySqlGraphHostProtectionRollback.Unverified, result);
        Assert.True(boundary.MarkerCreated);
        Assert.False(rolledBack);
        Assert.False(released);
        Assert.True(witness.Active);
        Assert.IsType<InvalidOperationException>(forward);
        Assert.IsType<ObjectDisposedException>(scalar);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Does not traverse cleared client witnesses or mint restoration from a disposed handle.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReconcileRollbackAsync_DisposedHostProtection_ReturnsUnverifiedAfterRealMarkerRollback(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var protection = await MySqlGraphHostDomainProtection.AcquireAsync(
            scope,
            [Request(binding)],
            cancellationToken);

        protection.Dispose();
        await scope.CompensateAsync(new InvalidOperationException("End disposed-handle control."), cancellationToken);
        var witness = await MySqlGraphMutationWitness.CaptureAsync(scope, cancellationToken)
            ?? throw new InvalidOperationException("The original native epoch has no usable cleanup witness.");

        // Act
        var result = await protection.ReconcileRollbackAsync(scope, boundary, witness, cancellationToken);

        // WHY: The explicit release of scope creates the expired/released-owner state tested by the following
        // operation (Assert.Equal(MySqlGraphHostProtectionRollback.Unverified, result);); automatic scope cleanup
        // occurs too late.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();

        // Assert
        Assert.Equal(MySqlGraphHostProtectionRollback.Unverified, result);
        Assert.True(boundary.MarkerRolledBack);
        Assert.True(boundary.MarkerReleased);
        Assert.True(witness.Active);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Retains the unchanged mutation primary and ordinary observation aggregation separately.</summary>
    [Theory]
    [MemberData(nameof(RuntimeReaderCases))]
    public async Task EnsureTransactionalAsync_RuntimeAndEngineReaders_UseTheActualCallerCleanupAuthority(
        string target,
        string stage,
        bool mutation,
        bool cancel
    )
    {
        // Arrange
        var cleanupCancellationToken = TestContext.Current.CancellationToken;
        using var provided = CancellationTokenSource.CreateLinkedTokenSource(cleanupCancellationToken);
        var cancellationToken = provided.Token;
        await using var database = await CreateDatabaseAsync(target, cleanupCancellationToken);
        var managedReadFailure = new InvalidOperationException("A managed wrapper cannot supply runtime facts.");
        var cleanupFailure = new IOException("Injected independent runtime-facts reader disposal failure.");
        var prefix = stage is "facts"
            ? "SELECT VERSION(), DATABASE(), @@innodb_page_size"
            : "SELECT requested.Ordinal, actual.ENGINE";

        var fault = new CatalogReaderFault(
            managedReadFailure,
            cleanupFailure,
            prefix,
            cancelAfterNativeRead: cancel
                ? provided
                : null);

        await using var context = database.CreateContext(interceptor: fault);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cleanupCancellationToken);

        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 128 },
            cancellationToken);

        MySqlGraphMutationScope? scope = null;
        MySqlGraphSession? session = null;
        var boundary = new MySqlGraphMutationBoundary();
        MySqlGraphRuntimeFacts? runtime = null;

        if (mutation)
        {
            scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

            if (stage is "engine")
            {
                runtime = await MySqlGraphRuntimeFacts.ReadAsync(scope.Lease, execution, cancellationToken);
            }
        }
        else
        {
            session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);

            if (stage is "engine")
            {
                runtime = await MySqlGraphRuntimeFacts.ReadAsync(session, cancellationToken);
            }
        }

        var entity = context.Model.FindEntityType(typeof(Owner))
            ?? throw new InvalidOperationException("The actual runtime qualification owner is absent.");

        fault.Armed = true;

        // Act
        var observed = await Record.ExceptionAsync(async () =>
        {
            if (scope is { } frame)
            {
                if (runtime is { } facts)
                {
                    await facts.EnsureTransactionalAsync(frame.Lease, execution, [entity], cancellationToken);
                }
                else
                {
                    await MySqlGraphRuntimeFacts.ReadAsync(frame.Lease, execution, cancellationToken);
                }
            }
            else if (session is { } observation)
            {
                if (runtime is { } facts)
                {
                    await facts.EnsureTransactionalAsync(observation, [entity], cancellationToken);
                }
                else
                {
                    await MySqlGraphRuntimeFacts.ReadAsync(observation, cancellationToken);
                }
            }
            else
            {
                throw new InvalidOperationException("The native parser has no actual execution owner.");
            }
        });

        fault.Armed = false;
        var recorded = boundary.CleanupFailures.ToArray();

        if (scope is not null)
        {
            await scope.CompensateAsync(
                observed ?? new InvalidOperationException("Expected parser failure."),
                cleanupCancellationToken);

            await scope.DisposeAsync();
        }

        if (session is not null)
        {
            await session.DisposeAsync();
        }

        await using var probe = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        probe.Transaction = host.GetDbTransaction();
        probe.CommandText = "SELECT 1";
        var native = await probe.ExecuteScalarAsync(cleanupCancellationToken);

        // Assert
        Assert.True(fault.Reader is { InnerDisposed: true, ManagedReadCalls: 0 });
        Assert.NotSame(managedReadFailure, observed);
        Assert.Equal(cancel, provided.IsCancellationRequested);
        Assert.Equal(1, Convert.ToInt32(native, CultureInfo.InvariantCulture));

        if (mutation)
        {
            Assert.Same(observed, boundary.PrimaryFailure);

            if (cancel)
            {
                Assert.Equal(
                    cancellationToken,
                    Assert.IsType<OperationCanceledException>(observed, exactMatch: false)
                        .CancellationToken);

                Assert.Same(cleanupFailure, Assert.Single(recorded));
                Assert.Same(cleanupFailure, Assert.Single(boundary.CleanupFailures));
            }
            else
            {
                Assert.Same(cleanupFailure, observed);
                Assert.Empty(recorded);
                Assert.Empty(boundary.CleanupFailures);
            }
        }
        else
        {
            if (cancel)
            {
                var causes = Assert.IsType<AggregateException>(observed)
                    .InnerExceptions;

                Assert.Equal(2, causes.Count);
                Assert.Equal(
                    cancellationToken,
                    Assert.IsType<OperationCanceledException>(causes[0], exactMatch: false)
                        .CancellationToken);

                Assert.Same(cleanupFailure, causes[1]);
            }
            else
            {
                Assert.Same(cleanupFailure, observed);
            }

            Assert.Null(boundary.PrimaryFailure);
            Assert.Empty(recorded);
            Assert.Empty(boundary.CleanupFailures);
        }

        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Consumes new addresses only under the previously captured mapped ordinary header.</summary>
    [Theory]
    [MemberData(nameof(CapturedParticipationCases))]
    public async Task ObserveParticipationAsync_CapturedParticipation_UsesOrdinaryHeaderAndPreservesOwnedAccounting(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await SeedParticipationAsync(database, mode is "large", cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var proof = binding.Descriptor.HostReadProofs.Single();
        var node = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode);
        var owner = proof.OwnerSource ?? throw new InvalidOperationException("The selected Host owner is absent.");
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var protection = await MySqlGraphHostDomainProtection.AcquireAsync(
            scope,
            [new MySqlGraphHostDomainProtection.DomainRequest(binding, proof, GraphInstanceKey.Of(7L), [])],
            cancellationToken);

        var captured = protection.Witnesses[0];
        var selected = mode is "large"
            ? new MySqlGraphHostDomainProtection.SourceAddress[70]
            :
            [
                new MySqlGraphHostDomainProtection.SourceAddress(node, [11L]),
                new MySqlGraphHostDomainProtection.SourceAddress(node, [21L]),
                new MySqlGraphHostDomainProtection.SourceAddress(node, [999L]),
                new MySqlGraphHostDomainProtection.SourceAddress(owner, [7L]),
            ];

        if (mode is "large")
        {
            for (var index = 0; index < selected.Length; index++)
            {
                selected[index] = new MySqlGraphHostDomainProtection.SourceAddress(node, [1000L + index]);
            }
        }

        using var canceled = new CancellationTokenSource();

        if (mode is "cancel")
        {
            await canceled.CancelAsync();
        }

        if (mode is "anchor-change")
        {
            await using var change = scope.Lease.NativeConnection.CreateCommand();
            change.Transaction = Assert.IsType<MySqlTransaction>(scope.Lease.NativeTransaction);
            change.CommandText = "UPDATE `HostProofOwners` SET `Revision` = 1 WHERE `Id` = 7";
            boundary.RecordPossibleEffect();
            await change.ExecuteNonQueryAsync(cancellationToken);
        }

        var before = execution.RetainedRecords;
        MySqlGraphHostDomainProtection.ParticipationPage? page = null;
        bool[]? values = null;
        Exception? disposed = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            page = await protection.ObserveParticipationAsync(
                captured,
                selected,
                mode is "cancel"
                    ? canceled.Token
                    : cancellationToken);
        });

        if (page is not null)
        {
            values = new bool[page.Count];

            for (var index = 0; index < values.Length; index++)
            {
                values[index] = page.Participates(index);
            }

            page.Dispose();
            disposed = Record.Exception(() => page.Participates(0));
        }

        var after = execution.RetainedRecords;
        var snapshot = captured.SnapshotVersion;

        // WHY: Release protection before the following parent proof/frame finalization (await
        // scope.CompensateAsync(); otherwise retained child ownership changes the tested completion/accounting
        // boundary.
        // ReSharper disable once DisposeOnUsingVariable
        protection.Dispose();
        await scope.CompensateAsync(
            failure ?? new InvalidOperationException("End participation-only control."),
            cancellationToken);

        // WHY: The Act phase deliberately closes scope before Assert.Equal(before, after); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();

        // Assert
        Assert.Equal(before, after);
        Assert.Equal(0L, snapshot);

        if (mode is "anchor-change")
        {
            Assert.Equal(
                GraphMutationRejectionReason.StateInvariantViolation,
                Assert.IsType<GraphMutationRejectedException>(failure)
                    .Reason);

            Assert.Null(page);
            Assert.Null(values);
        }
        else if (mode is "cancel")
        {
            Assert.Equal(
                canceled.Token,
                Assert.IsType<OperationCanceledException>(failure, exactMatch: false)
                    .CancellationToken);

            Assert.Null(page);
            Assert.Null(values);
        }
        else
        {
            Assert.Null(failure);
            Assert.NotNull(values);
            Assert.IsType<ObjectDisposedException>(disposed);

            if (mode is "large")
            {
                Assert.Equal(70, values.Length);

                for (var index = 0; index < values.Length; index++)
                {
                    Assert.Equal(index % 2 == 0, values[index]);
                }
            }
            else
            {
                Assert.Equal(s_expectedBoolTrueFalseFalseTrue, values);
            }
        }

        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Rejects a different captured header despite equal values or shared Host entity metadata.</summary>
    [Theory]
    [MemberData(nameof(ParticipationOwnershipCases))]
    public async Task ObserveParticipationAsync_CapturedParticipation_RequiresOriginalProtectionSourceAndLivePage(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var other = GraphBinding.Create(context, typeof(OtherHostGraph));
        var proof = binding.Descriptor.HostReadProofs.Single();
        var node = (mode is "foreign-source"
                ? other
                : binding).Descriptor.Sources
            .Single(source => source.Kind is GraphSourceKind.HostNode);

        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var first = await MySqlGraphHostDomainProtection.AcquireAsync(
            scope,
            [new MySqlGraphHostDomainProtection.DomainRequest(binding, proof, GraphInstanceKey.Of(7L), [])],
            cancellationToken);

        using var second = await MySqlGraphHostDomainProtection.AcquireAsync(
            scope,
            [new MySqlGraphHostDomainProtection.DomainRequest(binding, proof, GraphInstanceKey.Of(7L), [])],
            cancellationToken);

        var captured = mode is "foreign-witness"
            ? second.Witnesses[0]
            : first.Witnesses[0];

        MySqlGraphHostDomainProtection.ParticipationPage? page = null;
        Exception? released = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            page = await first.ObserveParticipationAsync(
                captured,
                [new MySqlGraphHostDomainProtection.SourceAddress(node, [11L])],
                cancellationToken);
        });

        // WHY: The Act phase deliberately closes first before if (page is not null) and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        first.Dispose();

        if (page is not null)
        {
            // WHY: The released page is intentionally accessed to verify that its ownership witness rejects reuse.
            // ReSharper disable once AccessToDisposedClosure
            released = Record.Exception(() => page.Participates(0));
            page.Dispose();
        }

        // WHY: Release second before the following parent proof/frame finalization (await scope.CompensateAsync();
        // otherwise retained child ownership changes the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        second.Dispose();
        await scope.CompensateAsync(
            failure ?? new InvalidOperationException("End captured ownership control."),
            cancellationToken);

        // WHY: The Act phase deliberately closes scope before if (mode is "released") and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();

        // Assert
        if (mode is "released")
        {
            Assert.Null(failure);
            Assert.NotNull(page);
            Assert.IsType<ObjectDisposedException>(released);
        }
        else
        {
            Assert.IsType<ArgumentException>(failure);
            Assert.Null(page);
        }

        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static async Task SeedParticipationAsync(
        NativeDatabase database,
        bool large,
        CancellationToken cancellationToken
    )
    {
        await using var context = database.CreateContext();
        await using var connection = new MySqlConnection(
            context.Database.GetDbConnection()
                .ConnectionString);

        await connection.OpenAsync(cancellationToken);

        if (!large)
        {
            await ExecuteAsync(
                connection,
                "INSERT INTO `HostProofRules` (`Id`,`DomainId`,`NodeId`,`Enabled`) VALUES (101,7,11,1),(201,8,21,1)",
                cancellationToken);

            return;
        }

        var nodes = new StringBuilder("INSERT INTO `HostProofNodes` (`Id`,`DomainId`) VALUES ");
        var rules = new StringBuilder("INSERT INTO `HostProofRules` (`Id`,`DomainId`,`NodeId`,`Enabled`) VALUES ");

        for (var index = 0; index < 70; index++)
        {
            if (index != 0)
            {
                nodes.Append(',');
                rules.Append(',');
            }

            var node = (1000 + index).ToString(CultureInfo.InvariantCulture);
            nodes
                .Append('(')
                .Append(node)
                .Append(",7)");

            rules
                .Append('(')
                .Append((2000 + index).ToString(CultureInfo.InvariantCulture))
                .Append(",7,")
                .Append(node)
                .Append(',')
                .Append(
                    index % 2 == 0
                        ? '1'
                        : '0')
                .Append(')');
        }

        await ExecuteAsync(connection, nodes.ToString(), cancellationToken);
        await ExecuteAsync(connection, rules.ToString(), cancellationToken);
    }

    private async Task<NativeDatabase> CreateDatabaseAsync(
        string target,
        CancellationToken cancellationToken
    )
    {
        var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var connection = new MySqlConnection(
            context.Database.GetDbConnection()
                .ConnectionString);

        await connection.OpenAsync(cancellationToken);

        // WHY: These committed baseline rows precede the tested frame. Selected Host-save
        // admission is tested elsewhere; setup must not fabricate its still-separate coordinator.
        await ExecuteAsync(
            connection,
            """
            INSERT INTO `HostProofOwners` (`Id`,`Revision`,`Incarnation`)
            VALUES
            (7,0,UNHEX('01010101010101010101010101010101')),(8,0,UNHEX('02020202020202020202020202020202')),
            (9,0,UNHEX('03030303030303030303030303030303'))
            """,
            cancellationToken);

        await ExecuteAsync(
            connection,
            "INSERT INTO `HostProofNodes` (`Id`,`DomainId`) VALUES (11,7),(21,8),(31,9)",
            cancellationToken);

        await ExecuteAsync(
            connection,
            "INSERT INTO `HostProofBarriers` (`Id`,`DomainId`) VALUES (600,6),(800,8),(900,9)",
            cancellationToken);

        return database;
    }

    private static MySqlGraphHostDomainProtection.DomainRequest Request(
        GraphBinding binding,
        long key = 7
    )
    {
        var proof = binding.Descriptor.HostReadProofs.Single();
        var source = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode);

        return new MySqlGraphHostDomainProtection.DomainRequest(
            binding,
            proof,
            GraphInstanceKey.Of(key),
            [new MySqlGraphHostDomainProtection.SourceAddress(source, [11L])]);
    }

    private static async Task<int> ExecuteAsync(
        MySqlConnection connection,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;

        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        ConfigureTables(model);
        Define<HostGraph>(model);
        Define<OtherHostGraph>(model);
    }

    private static void ConfigureTables(
        ModelBuilder model
    )
    {
        model
            .Entity<Owner>()
            .ToTable("HostProofOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Owner>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Node>()
            .ToTable("HostProofNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Node>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Node>()
            .HasIndex(row => row.DomainId);

        model
            .Entity<Rule>()
            .ToTable("HostProofRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Rule>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Rule>()
            .HasIndex(row => row.DomainId);

        model
            .Entity<Rule>()
            .HasOne<Node>()
            .WithMany(row => row.Rules)
            .HasForeignKey(row => row.NodeId);

        model
            .Entity<Barrier>()
            .ToTable("HostProofBarriers")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Barrier>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Barrier>()
            .HasIndex(row => row.DomainId);
    }

    private static void Define<TGraph>(
        ModelBuilder model
    )
        where TGraph : GraphAccess<long, long>
    {
        model.HasGraph<TGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<Owner>(owner => owner
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation));

            graph.HostNodes<Node>(node => node
                .HasGraphKey(row => row.DomainId)
                .HasNodeKey(row => row.Id)
                .WhereSource(row => row.Rules.Any(rule => rule.Enabled)));

            graph.HasHostReadProof<long>(
                "host-domain",
                proof => proof
                    .FromInstance<Owner>()
                    .HostNodes<Node>()
                    .Dependency<Rule>(row => row.DomainId)
                    .Dependency<Barrier>(row => row.DomainId));
        });
    }

    private static void ConfigurePrivate(
        ModelBuilder model,
        string mode
    )
    {
        ConfigureTables(model);
        model.HasGraph<PrivateHostGraph>(graph =>
        {
            graph.IsDirected();

            if (mode is "fixed")
            {
                graph.FixedInstance(7L);
            }
            else
            {
                graph.Instances<Owner>(owner =>
                {
                    owner.HasGraphKey(row => row.Id);

                    if (mode is "mixed" or "mixed-global")
                    {
                        owner.HasVersion(row => row.Revision);
                    }

                    if (mode is "mixed-reverse" or "mixed-global-reverse")
                    {
                        owner.HasIncarnation(row => row.Incarnation);
                    }

                    if (mode is "mixed" or "mixed-reverse" or "private" or "private-split")
                    {
                        owner.PrivateProofs(proof =>
                        {
                            if (mode is "mixed-reverse" or "private" or "private-split")
                            {
                                proof.Version();
                            }

                            if (mode is "mixed" or "private")
                            {
                                proof.Incarnation();
                            }

                            proof.ToTable("HostSourcePrivateProofs");
                        });
                    }
                });
            }

            graph.HostNodes<Node>(node =>
            {
                node.HasNodeKey(row => row.Id);

                if (mode is not "fixed")
                {
                    node.HasGraphKey(row => row.DomainId);
                }
            });

            if (mode is "mixed-global" or "mixed-global-reverse" or "private-split" or "global" or "fixed")
            {
                graph.PrivateInstanceProofs(proof =>
                {
                    if (mode is "mixed-global-reverse" or "global" or "fixed")
                    {
                        proof.Version();
                    }

                    if (mode is "mixed-global" or "private-split" or "global" or "fixed")
                    {
                        proof.Incarnation();
                    }

                    proof.ToTable("HostGlobalPrivateProofs");
                });
            }

            graph.HasHostReadProof<long>(
                "private-host-domain",
                proof =>
                {
                    if (mode is "global" or "fixed")
                    {
                        proof.FromPrivateInstance();
                    }
                    else
                    {
                        proof.FromInstance<Owner>();
                    }

                    proof.HostNodes<Node>();

                    if (mode is "fixed")
                    {
                        proof.FixedDependency<Barrier>();
                    }
                    else
                    {
                        proof.Dependency<Barrier>(row => row.DomainId);
                    }
                });
        });
    }

    private static void ConfigureComposite(
        ModelBuilder model,
        bool literal
    )
    {
        model
            .Entity<CompositeOwner>()
            .ToTable("CompositeOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.TenantId,
                row.Id,
            });

        model
            .Entity<CompositeOwner>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<CompositeNode>()
            .ToTable("CompositeNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CompositeNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<CompositeNode>()
            .HasIndex(row => new
            {
                row.TenantId,
                row.GraphId,
            });

        model
            .Entity<CompositeNode>()
            .HasIndex(row => row.GraphId);

        model
            .Entity<CompositeBarrier>()
            .ToTable("CompositeBarriers")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CompositeBarrier>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<CompositeBarrier>()
            .HasIndex(row => new
            {
                row.TenantId,
                row.GraphId,
            });

        var shape = GraphKey.Components(
            (Domain key) => new
            {
                key.Tenant,
                key.Id,
            },
            parts => new Domain(parts.Tenant, parts.Id));

        model.HasGraph<CompositeGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<CompositeOwner>(owner => owner
                .HasGraphKey(
                    shape,
                    row => new
                    {
                        Tenant = row.TenantId,
                        row.Id,
                    })
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation));

            graph.HostNodes<CompositeNode>(node =>
            {
                node
                    .HasNodeKey(row => row.Id)
                    .WhereSource(row => row.Enabled);

                if (literal)
                {
                    node.HasGraphKey(
                        shape,
                        row => new
                        {
                            Tenant = 1L,
                            Id = row.GraphId,
                        });
                }
                else
                {
                    node.HasGraphKey(
                        shape,
                        row => new
                        {
                            Tenant = row.TenantId,
                            Id = row.GraphId,
                        });
                }
            });

            graph.HasHostReadProof<Domain>(
                "composite-host-domain",
                proof => proof
                    .FromInstance<CompositeOwner>()
                    .HostNodes<CompositeNode>()
                    .DependencyComponents(
                        shape,
                        (CompositeBarrier row) => new
                        {
                            Tenant = row.TenantId,
                            Id = row.GraphId,
                        }));
        });
    }

    /// <summary>Injects a later ordinary-query fault or a deliberately uncoordinated actual owner rewrite.</summary>
    private sealed class ParticipationChunkFault : DbCommandInterceptor
    {
        private readonly string _mode;

        public ParticipationChunkFault(
            string mode
        )
        {
            _mode = mode;
        }

        internal bool Armed { get; set; }
        internal int Snapshots { get; private set; }
        internal Action? RecordEffect { get; set; }

        internal Exception LaterFailure { get; } =
            new InvalidOperationException("Injected later participation failure.");

        /// <inheritdoc />
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Armed
                || !command.CommandText.Contains("EXISTS", StringComparison.Ordinal)
                || !command.CommandText.Contains("HostProofOwners", StringComparison.Ordinal)
                || command.CommandText.Contains("FOR UPDATE", StringComparison.Ordinal))
            {
                return result;
            }

            Snapshots++;

            if (Snapshots == 2
                && _mode is "later-fault")
            {
                throw LaterFailure;
            }

            if (Snapshots == 2
                && _mode is "anchor-change")
            {
                var recordEffect = RecordEffect
                    ?? throw new InvalidOperationException("The adversarial writer has no actual boundary sink.");

                var connection = command.Connection
                    ?? throw new InvalidOperationException("The ordinary projection lost its native connection.");

                await using var update = connection.CreateCommand();
                update.Transaction = command.Transaction
                    ?? throw new InvalidOperationException("The ordinary projection lost its actual Host transaction.");

                update.CommandText = "UPDATE `HostProofOwners` SET `Revision` = 1 WHERE `Id` = 7";

                // WHY: This intentionally violates coordinated writer admission to prove that
                // a second subset cannot silently replace the already captured original B.
                recordEffect();
                await update.ExecuteNonQueryAsync(cancellationToken);
            }

            return result;
        }
    }

    /// <summary>Faults one real selected reader after native execution while retaining its native disposal.</summary>
    private sealed class CatalogReaderFault
        : DbCommandInterceptor
    {
        private readonly CancellationTokenSource? _cancelAfterNativeRead;
        private readonly Exception _cleanupFailure;
        private readonly Exception _readFailure;

        public CatalogReaderFault(
            Exception readFailure,
            Exception cleanupFailure,
            string prefix = "SELECT r.positionId, c.COLUMN_TYPE",
            CancellationTokenSource? cancelAfterNativeRead = null
        )
        {
            _readFailure = readFailure;
            _cleanupFailure = cleanupFailure;
            _cancelAfterNativeRead = cancelAfterNativeRead;
            Prefix = prefix;
        }

        internal bool Armed { get; set; }
        internal string Prefix { get; set; }
        internal NativeFaultReader? Reader { get; private set; }

        /// <inheritdoc />
        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed
                && Reader is null
                && command.CommandText.StartsWith(Prefix, StringComparison.Ordinal))
            {
                Reader = new NativeFaultReader(result, _readFailure, _cleanupFailure);

                // WHY: Cancellation is real and belongs to the supplied request token after
                // actual native execution. The managed reader remains only the EF cleanup owner.
                _cancelAfterNativeRead?.Cancel();

                return ValueTask.FromResult<DbDataReader>(Reader);
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Names the actual composite domain definition.</summary>
    public sealed class CompositeGraph : GraphAccess<Domain, long>;

    /// <summary>Names selected existing private component ownership without supplying initialization.</summary>
    public sealed class PrivateHostGraph : GraphAccess<long, long>;

    /// <summary>Preserves both independent canonical coordinates.</summary>
    /// <param name="Tenant">The tenant coordinate.</param>
    /// <param name="Id">The instance coordinate within the tenant.</param>
    public readonly record struct Domain(
        long Tenant,
        long Id
    );

    /// <summary>Owns a real composite domain and its existing Host proof components.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeOwner
    {
        /// <summary>Gets or sets the first actual domain coordinate.</summary>
        public long TenantId { get; set; }

        /// <summary>Gets or sets the second actual domain coordinate.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the existing Host revision.</summary>
        public long Revision { get; set; }

        /// <summary>Gets or sets the existing Host lifetime.</summary>
        public Guid Incarnation { get; set; }
    }

    /// <summary>Keeps physical identity separate from composite graph membership.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeNode
    {
        /// <summary>Gets or sets the complete physical locator.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the first domain coordinate.</summary>
        public long TenantId { get; set; }

        /// <summary>Gets or sets the second domain coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the existing local participation predicate.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Exposes a complete composite dependency domain independently of its own locator.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeBarrier
    {
        /// <summary>Gets or sets the complete physical locator.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the first domain coordinate.</summary>
        public long TenantId { get; set; }

        /// <summary>Gets or sets the second domain coordinate.</summary>
        public long GraphId { get; set; }
    }

    /// <summary>Names the first actual finite Host domain definition.</summary>
    public sealed class HostGraph : GraphAccess<long, long>;

    /// <summary>Names an independent definition sharing this Host context and proof-owner table.</summary>
    public sealed class OtherHostGraph : GraphAccess<long, long>;

    /// <summary>Stores existing mapped Host version and lifetime components.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Owner
    {
        /// <summary>Gets or sets the complete graph domain.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the existing Host revision.</summary>
        public long Revision { get; set; }

        /// <summary>Gets or sets the existing Host lifetime identity.</summary>
        public Guid Incarnation { get; set; }
    }

    /// <summary>Exposes participation controlled by an actual related Rule root.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Node
    {
        /// <summary>Gets or sets the complete physical locator.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the domain projection.</summary>
        public long DomainId { get; set; }

        /// <summary>Gets or sets the actual navigation used by the existing source predicate.</summary>
        public List<Rule> Rules { get; set; } = [];
    }

    /// <summary>Represents declared writers affecting actual node participation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Rule
    {
        /// <summary>Gets or sets the complete physical locator.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the old/current domain projection.</summary>
        public long DomainId { get; set; }

        /// <summary>Gets or sets the existing host node relationship.</summary>
        public long NodeId { get; set; }

        /// <summary>Gets or sets the existing participation value.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Isolates native dependency gap locks from FK parent-row locking.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Barrier
    {
        /// <summary>Gets or sets the complete physical locator.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the complete domain projection.</summary>
        public long DomainId { get; set; }
    }
}
