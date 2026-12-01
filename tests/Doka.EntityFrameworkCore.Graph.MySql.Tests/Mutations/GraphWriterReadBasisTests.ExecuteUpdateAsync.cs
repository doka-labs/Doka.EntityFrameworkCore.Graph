namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriterReadBasisTests
{
    /// <summary>Distinguishes changed incarnations from unchanged and already executed own writes.</summary>
    [Theory]
    [MemberData(nameof(IncarnationReads))]
    public async Task ExecuteUpdateAsync_DeletedNewUnchangedAnd_OwnWrittenRowsKeepTheirDistinctNativeVisibility(
        string target,
        string profile,
        string change,
        string read
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        var extraId = WriterReadBasisFixture.InsertedNodeId;

        if (change == "deleted")
        {
            await using var seed = fixture.CreateContext();
            seed.Nodes.Add(
                new WriterReadNode
                {
                    StorageId = 106,
                    GraphId = 7,
                    PublicId = extraId,
                    TenantId = 1,
                    Enabled = true,
                    Version = 1,
                    Payload = "delete-before",
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var host = fixture.CreateContext();
        var owned = await WriterReadBasisFixture.OpenOwnedSessionAsync(
            host,
            Enum.Parse<WriterSnapshotProfile>(profile),
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await WriteHostSentinelAsync(host, cancellationToken);
        var id = change is "deleted" or "new"
            ? extraId
            : WriterReadBasisFixture.PrimaryNodeId;

        var beforeFacts = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var before = await WriterReadBasisFixture
            .ProjectNodes(
                WriterReadBasisFixture
                    .OrdinaryRoot(host, 7, id)
                    .Where(row => row.Enabled))
            .SingleOrDefaultAsync(cancellationToken);

        int changed;

        // Act
        if (change == "own")
        {
            changed = await host
                .Nodes
                .Where(row => row.StorageId == 101)
                .ExecuteUpdateAsync(
                    update => update
                        .SetProperty(row => row.Version, 2L)
                        .SetProperty(row => row.Payload, "own-after"),
                    cancellationToken);
        }
        else
        {
            await using var writer = fixture.CreateContext();
            await using var write = await writer.Database.BeginTransactionAsync(cancellationToken);

            switch (change)
            {
                case "deleted":
                    changed = await writer
                        .Nodes
                        .Where(row => row.StorageId == 106)
                        .ExecuteDeleteAsync(cancellationToken);

                    break;
                case "new":
                    writer.Nodes.Add(
                        new WriterReadNode
                        {
                            StorageId = 106,
                            GraphId = 7,
                            PublicId = extraId,
                            TenantId = 1,
                            Enabled = true,
                            Version = 1,
                            Payload = "inserted-after",
                        });

                    changed = await writer.SaveChangesAsync(cancellationToken);
                    break;
                case "unchanged":
                    changed = await writer
                        .Nodes
                        .Where(row => row.StorageId == 102)
                        .ExecuteUpdateAsync(
                            update => update.SetProperty(row => row.Payload, "unrelated-after"),
                            cancellationToken);

                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(change));
            }

            await write.CommitAsync(cancellationToken);
        }

        var oracle = await fixture.ReadFreshNodeAsync(7, id, cancellationToken);
        var nativeStart = host.NativeCommands.Count;
        WriterReadRow? observed = null;
        using var observation = fixture.Probe.Observe();

        var error = await Record.ExceptionAsync(async () =>
        {
            observed = read switch
            {
                "ordinary" => await WriterReadBasisFixture
                    .ProjectNodes(
                        WriterReadBasisFixture
                            .OrdinaryRoot(host, 7, id)
                            .Where(row => row.Enabled))
                    .SingleOrDefaultAsync(cancellationToken),
                "mapped" => await WriterReadBasisFixture
                    .ProjectNodes(
                        WriterReadBasisFixture
                            .CurrentRoot(host, 7, id, WriterReadLock.Share)
                            .Where(row => row.Enabled))
                    .SingleOrDefaultAsync(cancellationToken),
                "native" => await WriterReadBasisFixture.ReadNativeNodeAsync(
                    host,
                    7,
                    id,
                    WriterReadLock.Share,
                    cancellationToken),
                _ => throw new ArgumentOutOfRangeException(nameof(read)),
            };
        });

        var afterFacts = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var ownSentinel = error is null
            ? await host
                .Sentinels
                .AsNoTracking()
                .Where(row => row.Id == 1)
                .Select(row => row.Value)
                .SingleAsync(cancellationToken)
            : null;

        var sentinel = await fixture.ReadFreshSentinelAsync(1, cancellationToken);
        var commands = fixture.Probe.Commands;
        var nativeCommands = host
            .NativeCommands
            .Skip(nativeStart)
            .ToArray();

        var cleanup = await Record.ExceptionAsync(() => transaction.RollbackAsync(cancellationToken));

        // WHY: Dispose the rolled-back EF transaction wrapper before restoring the original session isolation and
        // read-view configuration.
        // ReSharper disable once DisposeOnUsingVariable
        await transaction.DisposeAsync();
        await WriterReadBasisFixture.RestoreOwnedSessionAsync(host, owned, cancellationToken);
        WriteEvidence(
            "incarnation " + change + " " + read,
            target,
            profile,
            beforeFacts,
            afterFacts,
            before,
            observed,
            oracle,
            ownSentinel,
            sentinel,
            error,
            cleanup,
            commands,
            nativeCommands);

        // Assert
        var deletedBefore = new WriterReadRow(
            106,
            7,
            extraId,
            1,
            true,
            false,
            1,
            "delete-before");

        var insertedAfter = new WriterReadRow(
            106,
            7,
            extraId,
            1,
            true,
            false,
            1,
            "inserted-after");

        var ownAfter = BeforeRow() with
        {
            Version = 2,
            Payload = "own-after",
        };

        Assert.Equal(1, changed);
        Assert.Equal(
            change switch
            {
                "deleted" => deletedBefore,
                "new" => null,
                _ => BeforeRow(),
            },
            before);

        Assert.Equal(
            change switch
            {
                "deleted" => null,
                "new" => insertedAfter,
                _ => BeforeRow(),
            },
            oracle);

        if (read != "ordinary"
            && change == "new"
            && owned.Applied.SnapshotIsolation)
        {
            Assert.Equal(
                1020,
                Assert.IsType<MySqlException>(error)
                    .Number);

            Assert.Null(observed);
            Assert.False(afterFacts.InTransaction);
        }
        else
        {
            Assert.Null(error);
            var expected = change switch
            {
                "deleted" => read == "ordinary"
                    ? deletedBefore
                    : null,
                "new" => read == "ordinary"
                    ? null
                    : insertedAfter,
                "unchanged" => BeforeRow(),
                "own" => ownAfter,
                _ => throw new ArgumentOutOfRangeException(nameof(change)),
            };

            Assert.Equal(expected, observed);
            Assert.True(afterFacts.InTransaction);
            Assert.Equal("host-pending", ownSentinel);
        }

        Assert.Null(cleanup);
        Assert.Equal("committed-before", sentinel);
        Assert.Equal(beforeFacts.ConnectionId, afterFacts.ConnectionId);
        Assert.Equal(beforeFacts.TransactionId, afterFacts.TransactionId);
        Assert.Equal(beforeFacts.SnapshotIsolation, afterFacts.SnapshotIsolation);
        Assert.Equal(0, afterFacts.TrackedEntries);
        Assert.Equal(0, host.NativeOpenReaders);
        Assert.Equal(0, fixture.Probe.OpenReaders);
        Assert.Equal(0, fixture.Probe.HostMaterializations);
    }
}
