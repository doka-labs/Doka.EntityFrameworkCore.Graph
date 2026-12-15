namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofInheritanceApplicabilityTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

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

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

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
}
