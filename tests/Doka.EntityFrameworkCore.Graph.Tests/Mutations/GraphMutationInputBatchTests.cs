namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks bounded staged-input ownership, alias accounting and failure before application.</summary>
public sealed class GraphMutationInputBatchTests
{
    /// <summary>Projects the canonical named key and preserves an explicitly supplied nullable payload.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("memo")]
    public void ToQueryString_ProjectedSpecifiedFactories_PreserveNamedKeysAndNullableClaims(
        string? note
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureScim);
        var layout = ProjectedLayout(
            context,
            row => new GraphBulkInput<ResourceKey, MembershipId, string?, int>(
                GraphValue.Specified(row.Id),
                new EdgeInput<ResourceKey>(
                    new ResourceKey(row.MemberKind, row.MemberLocalId),
                    new ResourceKey(row.GroupKind, row.GroupLocalId),
                    null),
                GraphValue.Specified(row.Note),
                0));

        var input = new MembershipRow
        {
            Id = new MembershipId(Guid.NewGuid()),
            MemberKind = 0,
            MemberLocalId = 11,
            GroupKind = 1,
            GroupLocalId = 22,
            Note = note,
        };

        var source = OfflineModelFixture
            .Descriptor<ScimGraph>(context)
            .Sources
            .Single(candidate => candidate.Kind is GraphSourceKind.Edge);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), TestContext.Current.CancellationToken);

        // Act
        var sql = layout
            .Project(context.Set<MembershipRow>())
            .ToQueryString();

        var cells = layout
            .Projection
            .Compile()(input);

        var restored = layout.Restore(cells, 0);
        using var claims = layout.Input(cells)!.Read(source, execution);

        // Assert
        Assert.Contains("Memberships", sql, StringComparison.Ordinal);
        Assert.True(restored.Key.IsSpecified);
        Assert.Equal(input.Id, restored.Key.Value);
        Assert.Equal(new ResourceKey(0, 11), restored.Structure.Source);
        Assert.Equal(new ResourceKey(1, 22), restored.Structure.Target);
        Assert.Equal(
            note,
            Assert.Single(claims.Values)
                .Value);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Reduces explicit omission without evaluating its unavailable Value property.</summary>
    [Fact]
    public void ToQueryString_ProjectedOmittedFactory_ProducesNoDataClaim()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureScim);
        var layout = ProjectedLayout(
            context,
            row => new GraphBulkInput<ResourceKey, MembershipId, string?, int>(
                GraphValue.Specified(row.Id),
                new EdgeInput<ResourceKey>(
                    new ResourceKey(row.MemberKind, row.MemberLocalId),
                    new ResourceKey(row.GroupKind, row.GroupLocalId),
                    null),
                GraphValue.Omitted<string?>(),
                0));

        var source = OfflineModelFixture
            .Descriptor<ScimGraph>(context)
            .Sources
            .Single(candidate => candidate.Kind is GraphSourceKind.Edge);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), TestContext.Current.CancellationToken);

        // Act
        var sql = layout
            .Project(context.Set<MembershipRow>())
            .ToQueryString();

        var cells = layout
            .Projection
            .Compile()(new MembershipRow());

        using var claims = layout.Input(cells)!.Read(source, execution);

        // Assert
        Assert.Contains("Memberships", sql, StringComparison.Ordinal);
        Assert.Empty(claims.Values);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>A matching method name on another owner cannot bypass ordinary expression evaluation.</summary>
    [Fact]
    public void Projection_ProjectedForeignSpecifiedMethod_RetainsItsOriginalBehavior()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureScim);
        var layout = ProjectedLayout(
            context,
            row => new GraphBulkInput<ResourceKey, MembershipId, string?, int>(
                GraphValue.Specified(row.Id),
                new EdgeInput<ResourceKey>(
                    new ResourceKey(row.MemberKind, row.MemberLocalId),
                    new ResourceKey(row.GroupKind, row.GroupLocalId),
                    null),
                ForeignFactory.Specified(row.Note),
                0));

        var projection = layout.Projection.Compile();

        // Act
        var failure =
            Assert.Throws<InvalidOperationException>(() => projection(new MembershipRow { Note = "sentinel" }));

        // Assert
        Assert.Equal("The foreign factory must execute for sentinel.", failure.Message);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static GraphMutationInputLayout<ScopeKey, ResourceKey, MembershipId, MembershipRow, string?, int>
        ProjectedLayout(
            MappingContext context,
            Expression<Func<MembershipRow, GraphBulkInput<ResourceKey, MembershipId, string?, int>>> normalize
        )
    {
        var binding = context
            .Graph<ScimGraph>()
            .InGraph(new ScopeKey(Guid.Empty, Guid.Empty))
            .Mutations()
            .Binding;

        var request = new GraphBulkRequest<ScopeKey, ResourceKey, MembershipId, MembershipRow, string?, int>(
            binding,
            null,
            null,
            context.Set<MembershipRow>(),
            normalize,
            ScimGraph.Note,
            true);

        return new GraphMutationInputLayout<ScopeKey, ResourceKey, MembershipId, MembershipRow, string?, int>(
            request,
            captureCorrelation: false);
    }

    /// <summary>Cancellation after native acquisition cannot publish captured rows or leak their reservation.</summary>
    [Fact]
    public async Task CaptureAsync_CancellationAfterFinalRead_DoesNotPublishAndReleasesTheOwnedRow()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();

        // WHY: An explicit cap enables accounting; unbounded executions intentionally omit the counter.
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
            cancellation.Token);

        var cells = new object?[] { 7L };
        var forwardedCancellationToken = CancellationToken.None;
        var published = false;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var capture = new GraphMutationInputBatch(execution, 1, 1, borrowed: false);
            await capture.CaptureAsync(
                (index, readCancellationToken) =>
                {
                    forwardedCancellationToken = readCancellationToken;
                    cancellation.Cancel();

                    return ValueTask.FromResult(new GraphRelationalMutationInputRow(index, cells));
                },
                cancellation.Token);

            published = capture.Rows.Count > 0;
        });

        // Assert
        Assert.Equal(cancellation.Token, forwardedCancellationToken);
        Assert.Equal(
            cancellation.Token,
            Assert.IsType<OperationCanceledException>(failure)
                .CancellationToken);

        Assert.False(published);
        Assert.Null(cells[0]);
        Assert.Equal(0L, execution.RetainedRecords);
    }

    /// <summary>Rejects insufficient ownership before the native source can allocate any buffered rows.</summary>
    [Fact]
    public void Constructor_Native_CaptureReservesItsCompleteBufferBeforeReading()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 41 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        var failure = Record.Exception(() => new GraphMutationInputBatch(execution, 4, 8, borrowed: false));

        // Assert
        Assert.Equal(
            GraphBudgetKind.RetainedSearchStates,
            Assert.IsType<GraphBudgetExceededException>(failure)
                .Budget);

        Assert.Equal(0L, execution.RetainedRecords);
    }

    /// <summary>Retains only row administration for direct-stage aliases and preserves their original values.</summary>
    [Fact]
    public async Task CaptureAsync_BorrowedDirectCells_AreNotReservedOrClearedASecondTime()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 42 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var originals = Enumerable
            .Range(0, 4)
            .Select(_ => new object?[]
            {
                "one",
                "two",
                "three",
                "four",
                "five",
                "six",
                "seven",
                "eight",
            })
            .ToArray();

        execution.Retain(36);
        object?[]? borrowed;
        long? captured;

        // Act
        using (var capture = new GraphMutationInputBatch(execution, 4, 8, borrowed: true))
        {
            await capture.CaptureAsync(
                (index, readCancellationToken) =>
                {
                    readCancellationToken.ThrowIfCancellationRequested();

                    return ValueTask.FromResult(new GraphRelationalMutationInputRow(index * 3L + 1, originals[index]));
                },
                CancellationToken.None);

            captured = execution.RetainedRecords;
            borrowed = capture.Rows[0].Values;
        }

        var retained = execution.RetainedRecords;
        execution.Release(36);

        // Assert
        Assert.Equal(42L, captured);
        Assert.Same(originals[0], borrowed);
        Assert.Equal(36L, retained);
        Assert.All(
            originals,
            values =>
            {
                Assert.Equal("one", values[0]);
                Assert.Equal("eight", values[7]);
            });

        Assert.Equal(0L, execution.RetainedRecords);
    }

    /// <summary>Clears partial native buffers and releases the complete reservation after source failure.</summary>
    [Fact]
    public async Task CaptureAsync_FailureMid_CaptureReleasesBuffersWithoutPublishingAPrefix()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 42 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var expected = new InvalidOperationException("The second native input read failed.");
        var first = new object?[]
        {
            1L,
            2L,
            3L,
            4L,
            5L,
            6L,
            7L,
            8L,
        };

        var reads = 0;
        var published = false;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var capture = new GraphMutationInputBatch(execution, 4, 8, borrowed: false);
            await capture.CaptureAsync(
                (index, readCancellationToken) =>
                {
                    readCancellationToken.ThrowIfCancellationRequested();
                    reads++;

                    return index == 0
                        ? ValueTask.FromResult(new GraphRelationalMutationInputRow(7, first))
                        : ValueTask.FromException<GraphRelationalMutationInputRow>(expected);
                },
                CancellationToken.None);

            published = capture.Rows.Count > 0;
        });

        // Assert
        Assert.Same(expected, failure);
        Assert.Equal(2, reads);
        Assert.False(published);
        Assert.All(first, Assert.Null);
        Assert.Equal(0L, execution.RetainedRecords);
    }

    private static class ForeignFactory
    {
        internal static GraphValue<T> Specified<T>(
            T value
        ) => throw new InvalidOperationException($"The foreign factory must execute for {value}.");
    }
}
