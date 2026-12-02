namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class SharedTableReadBasisTests
{
    /// <summary>Preserves the originating failure and releases native readers and finite state.</summary>
    [Theory]
    [MemberData(nameof(Failures))]
    public async Task OpenSource_FailedSharedPage_PreservesFailureAndClosesEveryOwnedResource(
        string target,
        string stage
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, false, false, false, cancellationToken);
        using var interrupted = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var fault = new SourceFault(stage, interrupted);
        await using var context = database.CreateContext(interceptor: fault);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            interrupted.Token);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            interrupted.Token);

        using var scope = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            7L,
            [source],
            null,
            interrupted.Token);

        var properties = new[] { source.Metadata.FindProperty(nameof(Detail.Payload))! };
        fault.Armed = true;
        s_conversionFailure.Value = stage is "converter"
            ? fault.Failure
            : null;

        Exception? failure;

        // Act
        try
        {
            failure = await Record.ExceptionAsync(async () =>
            {
                using var current = scope.OpenSource(source, properties);
                using var page = await current.ReadAsync(1, interrupted.Token);
            });
        }
        finally
        {
            s_conversionFailure.Value = null;
            fault.Armed = false;

            // WHY: Release scope before the following parent proof/frame finalization (await frame.CompensateAsync();
            // otherwise retained child ownership changes the tested completion/accounting boundary.
            // ReSharper disable once DisposeOnUsingVariable
            scope.Dispose();
        }

        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The source fault was lost."),
            CancellationToken.None);

        // Assert
        if (stage is "cancel")
        {
            Assert.Equal(
                interrupted.Token,
                Assert.IsType<OperationCanceledException>(failure, exactMatch: false)
                    .CancellationToken);
        }
        else
        {
            Assert.Same(fault.Failure, failure);
        }

        Assert.True(fault.Reached || stage is "converter");
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.False(boundary.EffectsMayHaveDispatched);
    }
}
