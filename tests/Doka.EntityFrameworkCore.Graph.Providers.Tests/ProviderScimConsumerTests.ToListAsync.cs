namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderScimConsumerTests
{
    /// <summary>Preserves direct precedence, cycles, native composition and exact page counts.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ToListAsync_PublicScimViews_PreserveCompositionAndDirectPrecedence(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = Context(database);
        await using var transaction =
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken);

        var service = new ScimMembershipService(host);

        // Act
        var direct = await service
            .DirectGroups(DirectoryId, Subject)
            .OrderBy(row => row.Value)
            .ToListAsync(cancellationToken);

        var reached = await service
            .TransitiveGroups(DirectoryId, Subject)
            .OrderBy(row => row.Value)
            .ToListAsync(cancellationToken);

        var page = await service
            .TransitiveGroups(DirectoryId, Subject)
            .OrderBy(row => row.Value)
            .ToPageAsync(new GraphPageRequest.Offset(1, 2, IncludeCount: true), cancellationToken);

        // Assert
        Assert.Equal(s_expectedProviderScimConsumer1, direct.Select(row => row.Value));
        Assert.All(direct, row => Assert.True(row.IsDirect));
        Assert.Equal(s_expectedProviderScimConsumer2, reached.Select(row => row.Value));
        Assert.Equal(s_expectedProviderScimConsumer3, reached.Select(row => row.IsDirect));
        Assert.Equal(s_expectedProviderScimConsumer4, page.Items.Select(row => row.Value));
        Assert.Equal(4L, page.TotalCount);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Converted directory keys and case/trailing-space distinct opaque IDs remain independent.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ToListAsync_PublicScimScopeAndOpaqueIdentifiers_PreserveNativeEquality(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, includeIndependentSubjects: true);
        await using var host = Context(database);
        await using var transaction =
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken);

        var service = new ScimMembershipService(host);

        // Act
        var original = await service
            .DirectGroups(DirectoryId, Subject)
            .OrderBy(row => row.Value)
            .ToListAsync(cancellationToken);

        var transitive = await service
            .TransitiveGroups(DirectoryId, Subject)
            .ToListAsync(cancellationToken);

        var trailing = await service
            .TransitiveGroups(
                DirectoryId,
                Subject with { Id = Subject.Id + " " })
            .ToListAsync(cancellationToken);

        var upper = await service
            .TransitiveGroups(
                DirectoryId,
                Subject with { Id = Subject.Id.ToUpperInvariant() })
            .ToListAsync(cancellationToken);

        var foreign = await service
            .DirectGroups(s_otherDirectoryId, Subject)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(s_expectedProviderScimConsumer1, original.Select(row => row.Value));

        if (database.Target.IsSqlServer)
        {
            // WHY: SQL Server equality ignores trailing spaces, so the padded subject is the original subject.
            Assert.Equal(
                transitive
                    .Select(row => row.Value)
                    .Order(StringComparer.Ordinal),
                trailing
                    .Select(row => row.Value)
                    .Order(StringComparer.Ordinal));
        }
        else
        {
            Assert.Empty(trailing);
        }

        Assert.Empty(upper);
        Assert.Equal(
            "Z",
            Assert.Single(foreign)
                .Value);
    }
}
