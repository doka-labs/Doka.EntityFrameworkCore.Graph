namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofInheritanceApplicabilityTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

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
        Assert.DoesNotContain(actualType.GetForeignKeys(), key => key.PrincipalEntityType.ClrType == typeof(OwnerB));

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

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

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

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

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
}
