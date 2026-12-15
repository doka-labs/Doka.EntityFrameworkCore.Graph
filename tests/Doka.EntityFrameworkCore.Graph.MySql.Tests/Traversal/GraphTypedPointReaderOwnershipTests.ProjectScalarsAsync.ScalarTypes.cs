namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTypedPointReaderOwnershipTests
{
    /// <summary>
    /// Every scalar type of a typed point read comes from the native reader, even when the Host reader returns other
    /// values for each of them.
    /// </summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ProjectScalarsAsync_ForgingHostReader_ReadsEveryScalarTypeFromTheNativeReader(
        string target
    )
    {
        // Arrange
        Expression[] Reads(
            Expression identity
        ) =>
        [
            Expression.GreaterThan(identity, Expression.Constant(10L)),
            Expression.Convert(identity, typeof(byte)),
            Expression.Convert(identity, typeof(short)),
            Expression.Convert(identity, typeof(decimal)),
            Expression.Convert(identity, typeof(double)),
            Expression.Convert(identity, typeof(float)),
            Expression.Call(identity, typeof(long).GetMethod(nameof(long.ToString), Type.EmptyTypes)!),
            Expression.Call(
                Expression.Constant(
                    new DateTime(
                        2026,
                        1,
                        1,
                        0,
                        0,
                        0,
                        DateTimeKind.Unspecified)),
                typeof(DateTime).GetMethod(nameof(DateTime.AddDays))!,
                Expression.Convert(identity, typeof(double))),
        ];

        // Act
        var run = await ProjectThroughHostReaderAsync(target, "forged-scalars", Reads);

        // Assert
        Assert.Null(run.Failure);
        Assert.Equal(
            [
                true,
                (byte)11,
                (short)11,
                11m,
                11d,
                11f,
                "11",
                new DateTime(
                    2026,
                    1,
                    12,
                    0,
                    0,
                    0,
                    DateTimeKind.Unspecified),
                0,
            ],
            run.Values!);

        Assert.Equal(0, run.Owner!.DataGetterCalls);
        Assert.Equal(1, run.Owner.DisposeCount);
        Assert.True(run.NativeClosed);
        Assert.Empty(run.CleanupFailures);
        Assert.Equal(0L, run.RetainedRecords);
        Assert.Equal(1, run.Live);
    }

    /// <summary>
    /// A native value that its typed getter cannot represent fails the read with the provider's error, closes both
    /// readers once and leaves the Host reader's getters unused.
    /// </summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ProjectScalarsAsync_UnrepresentableNativeScalar_FailsWithTheProviderErrorAndReleasesBothReaders(
        string target
    )
    {
        // Arrange
        Expression[] Reads(
            Expression identity
        ) => [Expression.Convert(Expression.Add(identity, Expression.Constant(300L)), typeof(byte))];

        // Act
        var run = await ProjectThroughHostReaderAsync(target, "wrapper", Reads);

        // Assert
        Assert.Null(run.Values);
        Assert.IsType<OverflowException>(run.Failure, exactMatch: false);
        Assert.Equal(0, run.Owner!.DataGetterCalls);
        Assert.Equal(1, run.Owner.DisposeCount);
        Assert.True(run.NativeClosed);
        Assert.Equal(0L, run.RetainedRecords);
        Assert.Equal(1, run.Live);
    }

    /// <summary>
    /// A Host reader callback that throws before returning its task fails the typed read with that exception and
    /// still closes the native reader.
    /// </summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ProjectScalarsAsync_HostExecutedCallbackThrows_FailsWithTheHostErrorAndClosesTheNativeReader(
        string target
    )
    {
        // Arrange
        Expression[] Reads(
            Expression identity
        ) => [identity];

        // Act
        var run = await ProjectThroughHostReaderAsync(target, "executed-throws", Reads);

        // Assert
        Assert.Null(run.Values);
        Assert.Equal(
            "Typed client projection failed.",
            Assert.IsType<InvalidOperationException>(run.Failure)
                .Message);

        Assert.Null(run.Owner);
        Assert.True(run.NativeClosed);
        Assert.Equal(0L, run.RetainedRecords);
        Assert.Equal(1, run.Live);
    }

    /// <summary>
    /// A Host command-created callback that adds a parameter to the typed point command is rejected before execution;
    /// Graph closes the created command and leaves no native reader open.
    /// </summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ProjectScalarsAsync_HostChangedCreatedCommand_IsRejectedBeforeExecution(
        string target
    )
    {
        // Arrange
        Expression[] Reads(
            Expression identity
        ) => [identity];

        // Act
        var run = await ProjectThroughHostReaderAsync(target, "created-parameter", Reads);

        // Assert
        Assert.Null(run.Values);
        Assert.Equal("The native point projection requires its genuine empty EF command.", run.Failure?.Message);

        Assert.Null(run.Owner);
        Assert.Equal(0L, run.RetainedRecords);
        Assert.Equal(1, run.Live);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    private async Task<ScalarRun> ProjectThroughHostReaderAsync(
        string target,
        string schedule,
        Func<Expression, Expression[]> reads
    )
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var database = await CreateAsync(target, cancellationToken, longLocator: true);
        var fault = new ReaderFault(schedule, operation);
        await using var context = database.CreateContext(interceptor: fault);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(TypedReaderLongGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            operation.Token);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var scope = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            7L,
            MySqlGraphFeatureSource.RequiredSources(binding.Descriptor),
            null,
            cancellationToken);

        using var features = new MySqlGraphFeatureSource(scope);
        var source = binding.Descriptor.Sources.Single(value => value.Kind is GraphSourceKind.Edge);
        using var current = features.Open(source);
        using var page = await current.ReadAsync(1, cancellationToken)
            ?? throw new InvalidOperationException("The genuine typed-reader source page is missing.");

        var row = Expression.Parameter(source.Metadata.ClrType, "typedScalars");
        var identity = GraphRelationalProjection.Property(
            row,
            source.Metadata.FindProperty(nameof(TypedReaderEdge.Id))!);

        // WHY: The first read of a page also runs its sequence probe; an unarmed read keeps the armed read to the
        // single typed command whose readers the test observes.
        using (await features.ProjectScalarsAsync(page, row, [identity], cancellationToken)) { }

        fault.Armed = true;
        object?[]? values = null;

        var failure = await Record.ExceptionAsync(async () =>
        {
            using var projected = await features.ProjectScalarsAsync(page, row, reads(identity), operation.Token);

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            values = projected[0]
                .ToArray();
        });

        fault.Armed = false;

        // WHY: The typed page is released before frame finalization and the host-reuse and ledger checks.
        // ReSharper disable once DisposeOnUsingVariable
        page.Dispose();

        // WHY: The current view is released before frame finalization and the host-reuse and ledger checks.
        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // WHY: The feature view is released before frame finalization and the host-reuse and ledger checks.
        // ReSharper disable once DisposeOnUsingVariable
        features.Dispose();

        // WHY: The scope is released before frame finalization and the host-reuse and ledger checks.
        // ReSharper disable once DisposeOnUsingVariable
        scope.Dispose();

        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, CancellationToken.None);
        }

        // WHY: The frame is closed before the host-reuse probe and the retained-resource checks.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var live = await ScalarAsync(context, cancellationToken);

        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(
            schedule is "created-parameter"
                ? 0
                : 1,
            fault.ExecutedCount);

        return new ScalarRun(
            failure,
            values,
            fault.Reader as OwnedReader,
            fault.NativeReader?.IsClosed is true,
            boundary.CleanupFailures,
            execution.RetainedRecords,
            live);
    }
}
