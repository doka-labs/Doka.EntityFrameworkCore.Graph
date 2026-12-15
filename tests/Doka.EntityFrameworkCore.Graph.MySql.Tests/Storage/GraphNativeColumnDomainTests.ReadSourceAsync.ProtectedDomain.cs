namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeColumnDomainTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>A matching CLR type cannot replace the canonical schema use's actual observed property.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ReadSourceAsync_ProtectedDomain_DoesNotAuthorizeAnotherSameClrProperty(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var definition = GraphBinding.Create(context, typeof(DomainGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            definition,
            execution,
            boundary,
            cancellationToken);

        var owner = definition.Descriptor.Sources.Single();
        var binding = GraphPrivateProofSchema.Bind(definition.Descriptor, owner);
        var code = owner.Metadata.FindProperty(nameof(DomainOwner.Code))!;
        var text = owner.Metadata.FindProperty(nameof(DomainOwner.Text))!;
        var (coordinate, use) = Copied(binding, code);
        using var sourceRange = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            owner.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        using var privateRange = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            binding.Source.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        Exception? failure;

        // Act
        using (var source = await ReadSourceAsync(frame, definition, owner, sourceRange, [text], cancellationToken))
        using (var targetColumns = await ReadPrivateAsync(
            frame,
            definition,
            binding,
            privateRange,
            [binding.Address[coordinate]],
            cancellationToken))
        {
            failure = Record.Exception(() =>
            {
                using var relation = MySqlGraphNativeColumnFacts.Relation.ForPrivateUse(

                    // WHY: Record.Exception completes this relation check before the frame and both column witnesses
                    // are disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    frame,
                    definition,
                    binding,
                    coordinate,
                    use,

                    // WHY: Record.Exception completes this relation check before the frame and both column witnesses
                    // are disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    source,

                    // WHY: Record.Exception completes this relation check before the frame and both column witnesses
                    // are disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    targetColumns);
            });
        }

        // WHY: Release sourceRange and privateRange before the following parent proof/frame finalization (await
        // frame.CompensateAsync(); otherwise retained child ownership changes the tested completion/accounting
        // boundary.
        // ReSharper disable once DisposeOnUsingVariable
        sourceRange.Dispose();

        // WHY: The private range is released before the parent proof and frame finalization, so no retained child
        // ownership remains.
        // ReSharper disable once DisposeOnUsingVariable
        privateRange.Dispose();
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The raw alias qualified."),
            cancellationToken);

        // Assert
        Assert.Equal(code.ClrType, text.ClrType);
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.False(boundary.EffectsMayHaveDispatched);
    }

    /// <summary>Detaches the original exact property selection before genuine catalog callbacks execute.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ReadSourceAsync_ProtectedColumnSelection_DoesNotFollowCallerArrayMutationDuringNativeRead(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var callback = new SelectionMutation();
        await using var context = database.CreateContext(interceptor: callback);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var definition = GraphBinding.Create(context, typeof(DomainGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            definition,
            execution,
            boundary,
            cancellationToken);

        var owner = definition.Descriptor.Sources.Single();
        var binding = GraphPrivateProofSchema.Bind(definition.Descriptor, owner);
        var code = owner.Metadata.FindProperty(nameof(DomainOwner.Code))!;
        var text = owner.Metadata.FindProperty(nameof(DomainOwner.Text))!;
        var (coordinate, use) = Copied(binding, code);
        IProperty[] selected = [code];
        using var sourceRange = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            owner.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        using var privateRange = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            binding.Source.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        callback.Selected = selected;
        callback.Replacement = text;
        bool current;

        // Act
        using (var source = await ReadSourceAsync(frame, definition, owner, sourceRange, selected, cancellationToken))
        using (var targetColumns = await ReadPrivateAsync(
            frame,
            definition,
            binding,
            privateRange,
            [binding.Address[coordinate]],
            cancellationToken))
        using (var relation = MySqlGraphNativeColumnFacts.Relation.ForPrivateUse(
            frame,
            definition,
            binding,
            coordinate,
            use,
            source,
            targetColumns))
        {
            relation.RequireCurrent(frame, code, binding.Address[coordinate]);
            current = true;
        }

        // WHY: Release sourceRange and privateRange before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        sourceRange.Dispose();

        // WHY: The private range is released before the parent proof and frame finalization, so no retained child
        // ownership remains.
        // ReSharper disable once DisposeOnUsingVariable
        privateRange.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(1, callback.Calls);
        Assert.True(callback.NativeCommand);
        Assert.Same(text, selected[0]);
        Assert.True(current);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.False(boundary.EffectsMayHaveDispatched);
    }
}
