namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Separates inherited TPH rows from genuine aliases sharing one physical row.</summary>
public sealed class GraphHostProofInheritanceApplicabilityTests
{
    private const string Discriminator = "RowKind";
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Initializes the service with the borrowed Host context.</summary>
    /// <param name="fixture">Owns the isolated native databases and selected Testcontainers profiles.</param>
    public GraphHostProofInheritanceApplicabilityTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Uses every selected native profile without changing the default server selection.</summary>
    public static TheoryData<string> Targets => GraphHostProofSaveTests.Targets;

    /// <summary>Checks mutable original/current discriminator changes with and without the second successor.</summary>
    public static TheoryData<string, bool> Transitions => GraphHostProofSaveTests.Compositions;

    /// <summary>Exercises ordinary A-only insertion and deletion with a stable mapped discriminator.</summary>
    public static TheoryData<string, bool> Changes => GraphHostProofSaveTests.Compositions;

    /// <summary>Checks generated and temporary discriminator inputs before native output capture.</summary>
    public static TheoryData<string, bool> Generated => GraphHostProofSaveTests.Compositions;

    /// <summary>Checks actual generated output with an absent sibling graph owner.</summary>
    public static TheoryData<string, bool> GeneratedMissingOwners => GraphHostProofSaveTests.Compositions;

    /// <summary>Checks three real writer states without creating an unrelated sibling graph owner.</summary>
    public static TheoryData<string, EntityState> MissingSiblingOwners
    {
        get
        {
            var values = new TheoryData<string, EntityState>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                values.Add(target.Alias, EntityState.Modified);
                values.Add(target.Alias, EntityState.Added);
                values.Add(target.Alias, EntityState.Deleted);
            }

            return values;
        }
    }

    /// <summary>
    /// An A-only update must not require the independent B stamp merely because fields are inherited.
    /// </summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_AnARowWithInheritedFields_DoesNotWriteTheIndependentSiblingBDomain(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureTph(model, mutableDiscriminator: false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedTphAsync(context, cancellationToken);
        await using var host =
            await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var row = await context
            .Set<SourceA>()
            .SingleAsync(cancellationToken);

        var owner = await context
            .Set<OwnerA>()
            .SingleAsync(cancellationToken);

        var discriminator = context
                .Model
                .FindEntityType(typeof(SourceA))
                ?.FindDiscriminatorProperty()
            ?? throw new InvalidOperationException("The actual TPH discriminator is missing.");

        var afterSave = discriminator.GetAfterSaveBehavior();
        var originalKind = context
            .Entry(row)
            .Property<string>(Discriminator)
            .OriginalValue;

        row.Enabled = false;
        owner.Version = "A-host-successor";
        Task<int>? hostTask = null;
        var calls = 0;

        // Act
        var operation = context.SaveGraphHostChangesAsync(
            callbackCancellationToken =>
            {
                calls++;

                // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                hostTask = context.SaveChangesAsync(callbackCancellationToken);

                return hostTask;
            },
            cancellationToken);

        var failure = await Record.ExceptionAsync(() => operation);
        int? hostResult = hostTask is { IsCompletedSuccessfully: true } successfulHost
            ? await successfulHost
            : null;

        int? operationResult = operation.IsCompletedSuccessfully
            ? await operation
            : null;

        var actualA = await context
            .Set<SourceA>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var actualB = await context
            .Set<SourceB>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var actualOwnerA = await context
            .Set<OwnerA>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var actualOwnerB = await context
            .Set<OwnerB>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(PropertySaveBehavior.Throw, afterSave);
        var actualType = context.Model.FindEntityType(typeof(SourceA))
            ?? throw new InvalidOperationException("The actual selected A leaf is missing.");

        Assert.Empty(actualType.GetDerivedTypes());
        Assert.Same(
            context.Model.FindEntityType(typeof(SourceBase)),
            actualType.FindProperty(nameof(SourceBase.Id))
                ?.DeclaringType);

        Assert.Same(
            context.Model.FindEntityType(typeof(SourceBase)),
            actualType.FindProperty(nameof(SourceBase.Enabled))
                ?.DeclaringType);

        Assert.Equal("A", originalKind);
        Assert.Equal(
            "A",
            context
                .Entry(row)
                .Property<string>(Discriminator)
                .CurrentValue);

        Assert.Equal(1, calls);
        var completedHost = Assert.IsType<Task<int>>(hostTask, exactMatch: false);
        Assert.Equal(TaskStatus.RanToCompletion, completedHost.Status);
        Assert.Equal(2, hostResult);
        Assert.Null(failure);
        Assert.Equal(2, operationResult);
        Assert.False(actualA.Enabled);
        Assert.True(actualB.Enabled);
        Assert.Equal("A-host-successor", actualOwnerA.Version);
        Assert.Equal("B-initial", actualOwnerB.Version);
        Assert.Equal(1001L, actualOwnerA.Incarnation);
        Assert.Equal(2001L, actualOwnerB.Incarnation);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>A deliberately writable discriminator must account for both original and proposed subtypes.</summary>
    [Theory]
    [MemberData(nameof(Transitions))]
    public async Task SaveGraphHostChangesAsync_AWritableDiscriminatorTransition_RequiresBothActualDomainSuccessors(
        string target,
        bool advanceB
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureTph(model, mutableDiscriminator: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedTphAsync(context, cancellationToken);
        await using var host =
            await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var row = await context
            .Set<SourceA>()
            .SingleAsync(cancellationToken);

        var ownerA = await context
            .Set<OwnerA>()
            .SingleAsync(cancellationToken);

        var ownerB = await context
            .Set<OwnerB>()
            .SingleAsync(cancellationToken);

        var discriminator = context
                .Model
                .FindEntityType(typeof(SourceA))
                ?.FindDiscriminatorProperty()
            ?? throw new InvalidOperationException("The actual TPH discriminator is missing.");

        var afterSave = discriminator.GetAfterSaveBehavior();
        var originalKind = context
            .Entry(row)
            .Property<string>(Discriminator)
            .OriginalValue;

        context
            .Entry(row)
            .Property<string>(Discriminator)
            .CurrentValue = "B";

        ownerA.Version = "A-host-successor";

        if (advanceB)
        {
            ownerB.Version = "B-host-successor";
        }

        Task<int>? hostTask = null;
        var calls = 0;

        // Act
        var operation = context.SaveGraphHostChangesAsync(
            callbackCancellationToken =>
            {
                calls++;

                // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                hostTask = context.SaveChangesAsync(callbackCancellationToken);

                return hostTask;
            },
            cancellationToken);

        var failure = await Record.ExceptionAsync(() => operation);
        int? hostResult = hostTask is { IsCompletedSuccessfully: true } successfulHost
            ? await successfulHost
            : null;

        int? operationResult = operation.IsCompletedSuccessfully
            ? await operation
            : null;

        var actualKind = await context
            .Set<SourceBase>()
            .Where(value => value.Id == 11)
            .Select(value => EF.Property<string>(value, Discriminator))
            .SingleAsync(cancellationToken);

        var actualOwnerA = await context
            .Set<OwnerA>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var actualOwnerB = await context
            .Set<OwnerB>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(PropertySaveBehavior.Save, afterSave);
        Assert.Equal("A", originalKind);
        Assert.Same(
            context.Model.FindEntityType(typeof(SourceA)),
            context.Entry(row)
                .Metadata);

        Assert.Equal(1, calls);
        var completedHost = Assert.IsType<Task<int>>(hostTask, exactMatch: false);
        Assert.Equal(TaskStatus.RanToCompletion, completedHost.Status);
        Assert.Equal(
            advanceB
                ? 3
                : 2,
            hostResult);

        if (advanceB)
        {
            Assert.Null(failure);
            Assert.Equal(3, operationResult);
            Assert.Equal("B", actualKind);
            Assert.Equal("A-host-successor", actualOwnerA.Version);
            Assert.Equal("B-host-successor", actualOwnerB.Version);
        }
        else
        {
            Assert.Equal(
                GraphMutationRejectionReason.StateInvariantViolation,
                Assert.IsType<GraphMutationRejectedException>(failure)
                    .Reason);

            Assert.Equal(
                GraphRollbackDisposition.ScopeRolledBackHostUsable,
                GraphFailures.Inspect(failure)
                    ?.Disposition);

            Assert.Equal("A", actualKind);
            Assert.Equal("A-initial", actualOwnerA.Version);
            Assert.Equal("B-initial", actualOwnerB.Version);
        }

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Known A insertion/deletion must not advance the independent disjoint B population.</summary>
    [Theory]
    [MemberData(nameof(Changes))]
    public async Task SaveGraphHostChangesAsync_StableAOnlyInsertionAndDeletion_DoNotRequireASiblingBSuccessor(
        string target,
        bool remove
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureTph(model, mutableDiscriminator: false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedTphAsync(context, cancellationToken);
        await using var host =
            await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var owner = await context
            .Set<OwnerA>()
            .SingleAsync(cancellationToken);

        owner.Version = "A-host-successor";
        var id = remove
            ? 11L
            : 33L;

        if (remove)
        {
            context.Remove(
                await context
                    .Set<SourceA>()
                    .SingleAsync(cancellationToken));
        }
        else
        {
            context.Add(
                new SourceA
                {
                    Id = id,
                    GraphId = 7,
                    Enabled = true,
                });
        }

        Task<int>? hostTask = null;
        var calls = 0;

        // Act
        var operation = context.SaveGraphHostChangesAsync(
            callbackCancellationToken =>
            {
                calls++;

                // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                hostTask = context.SaveChangesAsync(callbackCancellationToken);

                return hostTask;
            },
            cancellationToken);

        var failure = await Record.ExceptionAsync(() => operation);
        int? hostResult = hostTask is { IsCompletedSuccessfully: true } successfulHost
            ? await successfulHost
            : null;

        var actualA = await context
            .Set<SourceA>()
            .AsNoTracking()
            .AnyAsync(value => value.Id == id, cancellationToken);

        var actualB = await context
            .Set<SourceB>()
            .AsNoTracking()
            .CountAsync(cancellationToken);

        var actualOwnerA = await context
            .Set<OwnerA>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var actualOwnerB = await context
            .Set<OwnerB>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(1, calls);
        var completedHost = Assert.IsType<Task<int>>(hostTask, exactMatch: false);
        Assert.Equal(TaskStatus.RanToCompletion, completedHost.Status);
        Assert.Equal(2, hostResult);
        Assert.Null(failure);
        Assert.Equal(!remove, actualA);
        Assert.Equal(1, actualB);
        Assert.Equal("A-host-successor", actualOwnerA.Version);
        Assert.Equal("B-initial", actualOwnerB.Version);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>A disjoint filtered sibling does not require the existence of its graph owner.</summary>
    [Theory]
    [MemberData(nameof(MissingSiblingOwners))]
    public async Task SaveGraphHostChangesAsync_AnAOnlyWrite_DoesNotRequireAnUnrelatedSiblingGraphToExist(
        string target,
        EntityState state
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureTph(model, mutableDiscriminator: false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `InheritanceOwnerA` (`Id`,`Version`,`Incarnation`) VALUES (7,'A-initial',1001)""",
            cancellationToken);

        if (state is not EntityState.Added)
        {
            await context.Database.ExecuteSqlRawAsync(
                """INSERT INTO `ActualTphRows` (`Id`,`GraphId`,`Enabled`,`RowKind`) VALUES (11,7,1,'A')""",
                cancellationToken);
        }

        await using var host =
            await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var owner = await context
            .Set<OwnerA>()
            .SingleAsync(cancellationToken);

        owner.Version = "A-host-successor";

        if (state is EntityState.Added)
        {
            context.Add(
                new SourceA
                {
                    Id = 11,
                    GraphId = 7,
                    Enabled = true,
                });
        }
        else
        {
            var row = await context
                .Set<SourceA>()
                .SingleAsync(cancellationToken);

            if (state is EntityState.Deleted)
            {
                context.Remove(row);
            }
            else
            {
                row.Enabled = false;
            }
        }

        Task<int>? hostTask = null;
        var calls = 0;

        // Act
        var operation = context.SaveGraphHostChangesAsync(
            callbackCancellationToken =>
            {
                calls++;

                // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                hostTask = context.SaveChangesAsync(callbackCancellationToken);

                return hostTask;
            },
            cancellationToken);

        var failure = await Record.ExceptionAsync(() => operation);
        int? hostResult = hostTask is { IsCompletedSuccessfully: true } successfulHost
            ? await successfulHost
            : null;

        var actual = await context
            .Set<SourceA>()
            .AsNoTracking()
            .Where(value => value.Id == 11)
            .Select(value => (bool?)value.Enabled)
            .SingleOrDefaultAsync(cancellationToken);

        var siblingOwners = await context
            .Set<OwnerB>()
            .AsNoTracking()
            .CountAsync(cancellationToken);

        var actualOwner = await context
            .Set<OwnerA>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var actualType = context.Model.FindEntityType(typeof(SourceA))
            ?? throw new InvalidOperationException("The actual selected A type is missing.");

        // Assert
        Assert.DoesNotContain(
            actualType.GetForeignKeys(),
            key => key.PrincipalEntityType.ClrType == typeof(OwnerB));

        Assert.True(failure is null, failure?.ToString());
        Assert.Equal(1, calls);
        Assert.Equal(
            TaskStatus.RanToCompletion,
            Assert.IsType<Task<int>>(hostTask, exactMatch: false)
                .Status);

        Assert.Equal(2, hostResult);
        Assert.Equal(
            state switch
            {
                EntityState.Added => true,
                EntityState.Modified => false,
                _ => null,
            },
            actual);

        Assert.Equal(0, siblingOwners);
        Assert.Equal("A-host-successor", actualOwner.Version);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Uses the actual generated discriminator instead of frozen or temporary attempted values.</summary>
    [Theory]
    [MemberData(nameof(Generated))]
    public async Task SaveGraphHostChangesAsync_GeneratedDiscriminatorOutputs_CloseTheRealTransitionBeforeAcceptance(
        string target,
        bool temporary
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureGeneratedTph,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedTphAsync(context, cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """
            CREATE TRIGGER `InheritanceGeneratedKind` BEFORE UPDATE ON `ActualTphRows` FOR EACH ROW
            SET NEW.`RowKind` = 'B'
            """,
            cancellationToken);

        await using var host =
            await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var row = await context
            .Set<SourceA>()
            .SingleAsync(cancellationToken);

        var ownerA = await context
            .Set<OwnerA>()
            .SingleAsync(cancellationToken);

        var ownerB = await context
            .Set<OwnerB>()
            .SingleAsync(cancellationToken);

        row.Payload++;
        ownerA.Version = "A-host-successor";
        ownerB.Version = "B-host-successor";

        if (temporary)
        {
            var property = context
                .Entry(row)
                .Property<string>(Discriminator);

            property.CurrentValue = "?";
            property.IsTemporary = true;
        }

        Task<int>? hostTask = null;
        var calls = 0;

        // Act
        var operation = context.SaveGraphHostChangesAsync(
            callbackCancellationToken =>
            {
                calls++;

                // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                hostTask = context.SaveChangesAsync(callbackCancellationToken);

                return hostTask;
            },
            cancellationToken);

        var failure = await Record.ExceptionAsync(() => operation);
        int? hostResult = hostTask is { IsCompletedSuccessfully: true } successfulHost
            ? await successfulHost
            : null;

        var actualKind = await context
            .Set<SourceBase>()
            .Where(value => value.Id == 11)
            .Select(value => EF.Property<string>(value, Discriminator))
            .SingleAsync(cancellationToken);

        var actualOwnerA = await context
            .Set<OwnerA>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var actualOwnerB = await context
            .Set<OwnerB>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(1, calls);
        var completedHost = Assert.IsType<Task<int>>(hostTask, exactMatch: false);
        Assert.True(completedHost.IsCompletedSuccessfully, failure?.ToString());
        Assert.Equal(TaskStatus.RanToCompletion, completedHost.Status);
        Assert.Equal(3, hostResult);
        Assert.Null(failure);
        Assert.Equal("B", actualKind);
        Assert.Equal(
            "B",
            context
                .Entry(row)
                .Property<string>(Discriminator)
                .CurrentValue);

        Assert.Equal("A-host-successor", actualOwnerA.Version);
        Assert.Equal("B-host-successor", actualOwnerB.Version);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Real generated output can remain outside an absent sibling but cannot enter it without proof.</summary>
    [Theory]
    [MemberData(nameof(GeneratedMissingOwners))]
    public async Task SaveGraphHostChangesAsync_GeneratedOutput_KeepsAMissingSiblingExcludedOrRejectsItsActualEntry(
        string target,
        bool enterSibling
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureGeneratedTph,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `InheritanceOwnerA` (`Id`,`Version`,`Incarnation`) VALUES (7,'A-initial',1001)""",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `ActualTphRows` (`Id`,`GraphId`,`Enabled`,`RowKind`) VALUES (11,7,1,'A')""",
            cancellationToken);

        if (enterSibling)
        {
            await context.Database.ExecuteSqlRawAsync(
                """
                CREATE TRIGGER `InheritanceGeneratedKind` BEFORE UPDATE ON `ActualTphRows` FOR EACH ROW
                SET NEW.`RowKind` = 'B'
                """,
                cancellationToken);
        }
        else
        {
            await context.Database.ExecuteSqlRawAsync(
                """
                CREATE TRIGGER `InheritanceGeneratedKind` BEFORE UPDATE ON `ActualTphRows` FOR EACH ROW
                SET NEW.`RowKind` = 'A'
                """,
                cancellationToken);
        }

        await using var host =
            await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var row = await context
            .Set<SourceA>()
            .SingleAsync(cancellationToken);

        var owner = await context
            .Set<OwnerA>()
            .SingleAsync(cancellationToken);

        row.Payload++;
        owner.Version = "A-host-successor";
        Task<int>? hostTask = null;
        var calls = 0;

        // Act
        var operation = context.SaveGraphHostChangesAsync(
            callbackCancellationToken =>
            {
                calls++;

                // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                hostTask = context.SaveChangesAsync(callbackCancellationToken);

                return hostTask;
            },
            cancellationToken);

        var failure = await Record.ExceptionAsync(() => operation);
        int? hostResult = hostTask is { IsCompletedSuccessfully: true } successfulHost
            ? await successfulHost
            : null;

        var actualKind = await context
            .Set<SourceBase>()
            .Where(value => value.Id == 11)
            .Select(value => EF.Property<string>(value, Discriminator))
            .SingleAsync(cancellationToken);

        var actualPayload = await context
            .Set<SourceBase>()
            .Where(value => value.Id == 11)
            .Select(value => value.Payload)
            .SingleAsync(cancellationToken);

        var actualOwner = await context
            .Set<OwnerA>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var siblingOwners = await context
            .Set<OwnerB>()
            .AsNoTracking()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(1, calls);
        var completedHost = Assert.IsType<Task<int>>(hostTask, exactMatch: false);
        Assert.True(completedHost.IsCompletedSuccessfully, failure?.ToString());
        Assert.Equal(2, hostResult);

        if (enterSibling)
        {
            Assert.Equal(
                GraphMutationRejectionReason.StateInvariantViolation,
                Assert.IsType<GraphMutationRejectedException>(failure)
                    .Reason);

            Assert.Equal(
                GraphRollbackDisposition.ScopeRolledBackHostUsable,
                GraphFailures.Inspect(failure)
                    ?.Disposition);

            Assert.Equal(0L, actualPayload);
            Assert.Equal("A-initial", actualOwner.Version);
        }
        else
        {
            Assert.Null(failure);
            Assert.Equal(1L, actualPayload);
            Assert.Equal("A-host-successor", actualOwner.Version);
        }

        Assert.Equal("A", actualKind);
        Assert.Equal(0, siblingOwners);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Native discriminator aliases cannot be dismissed by CLR subtype or ordinal label equality.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_NativeCaseInsensitiveDiscriminatorAliases_KeepEveryAffectedProofDomain(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureAliasTph,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `InheritanceOwnerA` (`Id`,`Version`,`Incarnation`) VALUES (7,'A-initial',1001)""",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `InheritanceOwnerB` (`Id`,`Version`,`Incarnation`) VALUES (7,'B-initial',2001)""",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `ActualTphRows` (`Id`,`GraphId`,`Enabled`,`RowKind`) VALUES (11,7,1,'A')""",
            cancellationToken);

        await using var host =
            await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var row = await context
            .Set<SourceA>()
            .SingleAsync(cancellationToken);

        var beforeB = await context
            .Set<SourceB>()
            .AnyAsync(value => value.Id == 11 && value.Enabled, cancellationToken);

        var owner = await context
            .Set<OwnerA>()
            .SingleAsync(cancellationToken);

        row.Enabled = false;
        owner.Version = "A-host-successor";
        Task<int>? hostTask = null;
        var calls = 0;

        // Act
        var operation = context.SaveGraphHostChangesAsync(
            callbackCancellationToken =>
            {
                calls++;

                // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                hostTask = context.SaveChangesAsync(callbackCancellationToken);

                return hostTask;
            },
            cancellationToken);

        var failure = await Record.ExceptionAsync(() => operation);
        int? hostResult = hostTask is { IsCompletedSuccessfully: true } successfulHost
            ? await successfulHost
            : null;

        var actualA = await context
            .Set<SourceA>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var actualOwnerA = await context
            .Set<OwnerA>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var actualOwnerB = await context
            .Set<OwnerB>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.True(beforeB);
        Assert.Equal(1, calls);
        var completedHost = Assert.IsType<Task<int>>(hostTask, exactMatch: false);
        Assert.Equal(TaskStatus.RanToCompletion, completedHost.Status);
        Assert.Equal(2, hostResult);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(
            GraphRollbackDisposition.ScopeRolledBackHostUsable,
            GraphFailures.Inspect(failure)
                ?.Disposition);

        Assert.True(actualA.Enabled);
        Assert.Equal("A-initial", actualOwnerA.Version);
        Assert.Equal("B-initial", actualOwnerB.Version);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Preserves genuine shared-row aliases in actual native-model preflight metadata.</summary>
    /// <remarks>This control does not execute or qualify the shared-table Host-save route.</remarks>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task CaptureEntries_ATrueTable_SplitAliasKeepsTheCoveredOwnerInItsActualNativeModelPlan(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSplit,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `InheritanceOwnerB` (`Id`,`Version`,`Incarnation`) VALUES (7,'B-initial',2001)""",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `ActualSplitRows` (`Id`,`GraphId`,`Enabled`) VALUES (11,7,1)""",
            cancellationToken);

        var alias = await context
            .Set<SplitAlias>()
            .SingleAsync(cancellationToken);

        alias.Enabled = false;
        var definition = GraphBinding.Create(context, typeof(SplitGraph));
        var execution = new GraphExecutionScope(definition.QueryOptions, cancellationToken);
        using var plan = GraphHostMutationPlan.Create(context, execution);

        // Act
        plan.CaptureEntries();
        var domains = plan.Domains.ToArray();
        var principal = context.Model.FindEntityType(typeof(SplitPrincipal))
            ?? throw new InvalidOperationException("The actual split principal is missing.");

        var actualAlias = context.Model.FindEntityType(typeof(SplitAlias))
            ?? throw new InvalidOperationException("The actual split alias is missing.");

        // Assert
        Assert.NotSame(principal.GetRootType(), actualAlias.GetRootType());
        Assert.Equal(principal.GetTableName(), actualAlias.GetTableName());
        Assert.Equal(2, domains.Length);
        Assert.All(
            domains,
            domain =>
            {
                Assert.Equal(typeof(OwnerB), domain.Binding.Proof.OwnerSource?.Metadata.ClrType);
                Assert.Equal(typeof(SplitPrincipal), domain.Binding.Source?.Metadata.ClrType);
                Assert.Equal(7L, Assert.Single(domain.Components));
                Assert.Same(
                    actualAlias.FindProperty(nameof(SplitAlias.GraphId)),
                    domain.Binding.Properties[
                        principal.FindProperty(nameof(SplitPrincipal.GraphId))
                        ?? throw new InvalidOperationException("The principal graph coordinate is missing.")]);

                Assert.Contains(
                    actualAlias.FindProperty(nameof(SplitAlias.Enabled)),
                    domain.Binding.SelectedWriteProperties);
            });

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static void ConfigureTph(
        ModelBuilder model,
        bool mutableDiscriminator
    )
    {
        ConfigureOwners(model);
        model
            .Entity<SourceBase>()
            .ToTable("ActualTphRows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<SourceBase>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<SourceBase>()
            .Property(row => row.Payload)
            .HasDefaultValue(0L);

        model
            .Entity<SourceBase>()
            .HasDiscriminator<string>(Discriminator)
            .HasValue<SourceA>("A")
            .HasValue<SourceB>("B");

        model
            .Entity<SourceBase>()
            .Property<string>(Discriminator)
            .HasMaxLength(1)
            .Metadata
            .SetAfterSaveBehavior(
                mutableDiscriminator
                    ? PropertySaveBehavior.Save
                    : PropertySaveBehavior.Throw);

        MapEdge<EdgeA>(model, "InheritanceEdgesA");
        MapEdge<EdgeB>(model, "InheritanceEdgesB");

        // WHY: The role fields belong to the mapped base, but A/B are disjoint native row
        // populations. Independent owners make a wrongly propagated sibling obligation observable.
        model.HasGraph<GraphA>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<OwnerA>(source => source
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Version)
                .HasIncarnation(row => row.Incarnation));

            graph.Nodes<SourceA>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id)
                .WhereSource(row => row.Enabled));

            graph.Edges<EdgeA>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.From)
                .HasTarget(row => row.To));

            graph.HasHostReadProof<long>(
                "A-proof",
                proof => proof
                    .FromInstance<OwnerA>()
                    .Nodes<SourceA>()
                    .Edges<EdgeA>());
        });

        model.HasGraph<GraphB>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<OwnerB>(source => source
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Version)
                .HasIncarnation(row => row.Incarnation));

            graph.Nodes<SourceB>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id)
                .WhereSource(row => row.Enabled));

            graph.Edges<EdgeB>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.From)
                .HasTarget(row => row.To));

            graph.HasHostReadProof<long>(
                "B-proof",
                proof => proof
                    .FromInstance<OwnerB>()
                    .Nodes<SourceB>()
                    .Edges<EdgeB>());
        });
    }

    private static void ConfigureGeneratedTph(
        ModelBuilder model
    )
    {
        ConfigureTph(model, mutableDiscriminator: true);
        model
            .Entity<SourceBase>()
            .ToTable(table => table.HasTrigger("InheritanceGeneratedKind"));

        var property = model
            .Entity<SourceBase>()
            .Property<string>(Discriminator)
            .HasDefaultValue("A")
            .ValueGeneratedOnAddOrUpdate()
            .Metadata;

        property.SetBeforeSaveBehavior(PropertySaveBehavior.Ignore);
        property.SetAfterSaveBehavior(PropertySaveBehavior.Ignore);
    }

    private static void ConfigureAliasTph(
        ModelBuilder model
    )
    {
        ConfigureTph(model, mutableDiscriminator: false);

        // WHY: The declared CLR labels differ, but the actual unicode_ci column compares
        // A/a equally. Scalar EF participation therefore affects both logical source queries.
        model
            .Entity<SourceBase>()
            .HasDiscriminator<string>(Discriminator)
            .HasValue<SourceB>("a");
    }

    private static void ConfigureSplit(
        ModelBuilder model
    )
    {
        ConfigureOwners(model);
        model
            .Entity<SplitPrincipal>()
            .ToTable("ActualSplitRows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<SplitAlias>()
            .ToTable("ActualSplitRows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<SplitPrincipal>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<SplitAlias>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<SplitPrincipal>()
            .Property(row => row.GraphId)
            .HasColumnName("GraphId");

        model
            .Entity<SplitAlias>()
            .Property(row => row.GraphId)
            .HasColumnName("GraphId");

        model
            .Entity<SplitPrincipal>()
            .Property(row => row.Enabled)
            .HasColumnName("Enabled");

        model
            .Entity<SplitAlias>()
            .Property(row => row.Enabled)
            .HasColumnName("Enabled");

        model
            .Entity<SplitPrincipal>()
            .HasOne(row => row.Alias)
            .WithOne()
            .HasForeignKey<SplitAlias>(row => row.Id)
            .IsRequired();

        model
            .Entity<SplitPrincipal>()
            .Navigation(row => row.Alias)
            .IsRequired();

        MapEdge<EdgeB>(model, "InheritanceEdgesB");
        model.HasGraph<SplitGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<OwnerB>(source => source
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Version)
                .HasIncarnation(row => row.Incarnation));

            graph.Nodes<SplitPrincipal>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id)
                .WhereSource(row => row.Enabled));

            graph.Edges<EdgeB>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.From)
                .HasTarget(row => row.To));

            graph.HasHostReadProof<long>(
                "split-proof",
                proof => proof
                    .FromInstance<OwnerB>()
                    .Nodes<SplitPrincipal>()
                    .Edges<EdgeB>());
        });
    }

    private static void ConfigureOwners(
        ModelBuilder model
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<OwnerA>()
            .ToTable("InheritanceOwnerA")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<OwnerA>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<OwnerA>()
            .Property(row => row.Version)
            .HasMaxLength(80);

        model
            .Entity<OwnerB>()
            .ToTable("InheritanceOwnerB")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<OwnerB>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<OwnerB>()
            .Property(row => row.Version)
            .HasMaxLength(80);
    }

    private static void MapEdge<TEdge>(
        ModelBuilder model,
        string table
    )
        where TEdge : class
    {
        model
            .Entity<TEdge>()
            .ToTable(table)
            .UseStorageEngine("InnoDB")
            .HasKey("Id");

        model
            .Entity<TEdge>()
            .Property<long>("Id")
            .ValueGeneratedNever();
    }

    private static async Task SeedTphAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `InheritanceOwnerA` (`Id`,`Version`,`Incarnation`) VALUES (7,'A-initial',1001)""",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `InheritanceOwnerB` (`Id`,`Version`,`Incarnation`) VALUES (7,'B-initial',2001)""",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `ActualTphRows` (`Id`,`GraphId`,`Enabled`,`RowKind`) VALUES (11,7,1,'A'),(22,7,1,'B')""",
            cancellationToken);
    }

    /// <summary>Declares the independently protected A population.</summary>
    public sealed class GraphA : GraphAccess<long, long, long> { }

    /// <summary>Declares the independently protected B population.</summary>
    public sealed class GraphB : GraphAccess<long, long, long> { }

    /// <summary>Declares the real table-split metadata control.</summary>
    public sealed class SplitGraph : GraphAccess<long, long, long> { }

    /// <summary>Owns only A's opaque Host proof and stable lifetime.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class OwnerA
    {
        /// <summary>Gets or sets the complete graph coordinate.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the Host-generated opaque successor.</summary>
        public string Version { get; set; } = string.Empty;

        /// <summary>Gets or sets its nonreusing lifetime.</summary>
        public long Incarnation { get; set; }
    }

    /// <summary>Owns only B's opaque Host proof and stable lifetime.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class OwnerB
    {
        /// <summary>Gets or sets the complete graph coordinate.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the Host-generated opaque successor.</summary>
        public string Version { get; set; } = string.Empty;

        /// <summary>Gets or sets its nonreusing lifetime.</summary>
        public long Incarnation { get; set; }
    }

    /// <summary>Declares real inherited fields on the actual mapped TPH base.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public abstract class SourceBase
    {
        /// <summary>Gets or sets the physical and canonical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the inherited mapped graph coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the inherited participating-value field.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets unselected Host data whose update can generate the actual discriminator.</summary>
        public long Payload { get; set; }
    }

    /// <summary>Selects actual A discriminator rows.</summary>
    public sealed class SourceA : SourceBase { }

    /// <summary>Selects actual B discriminator rows.</summary>
    public sealed class SourceB : SourceBase { }

    /// <summary>Supplies A's independently mapped flat edge source.</summary>
    public sealed class EdgeA
    {
        /// <summary>Gets or sets its complete physical and canonical edge identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets its graph coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets its source node.</summary>
        public long From { get; set; }

        /// <summary>Gets or sets its target node.</summary>
        public long To { get; set; }
    }

    /// <summary>Supplies B's independently mapped flat edge source.</summary>
    public sealed class EdgeB
    {
        /// <summary>Gets or sets its complete physical and canonical edge identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets its graph coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets its source node.</summary>
        public long From { get; set; }

        /// <summary>Gets or sets its target node.</summary>
        public long To { get; set; }
    }

    /// <summary>Owns the selected logical population in a genuinely shared physical row.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SplitPrincipal
    {
        /// <summary>Gets or sets the physical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets its graph coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the selected physical value.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets the required actual table-split dependent.</summary>
        public required SplitAlias Alias { get; set; }
    }

    /// <summary>Can write the exact same physical graph and value columns through another actual EF root.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SplitAlias
    {
        /// <summary>Gets or sets the shared physical identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the actual shared graph coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the actual shared selected value.</summary>
        public bool Enabled { get; set; }
    }
}
