namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Owns graph reads and workspace lifetime within one unchanged, borrowed native host session.</summary>
internal sealed class MySqlGraphSession : IAsyncDisposable
{
    private bool _borrowed;
    private MySqlGraphRuntimeFacts? _runtimeFacts;

    private MySqlGraphSession(
        GraphBinding binding,
        GraphExecutionScope execution,
        MySqlGraphReadScope readScope
    )
    {
        Binding = binding;
        Execution = execution;
        ReadScope = readScope;
    }

    internal MySqlGraphMutationScope? MutationOwner { get; private init; }

    internal GraphBinding Binding { get; }
    internal DbContext Context => Binding.Context;
    internal GraphModelDescriptor Descriptor => Binding.Descriptor;
    internal GraphExecutionScope Execution { get; }
    internal MySqlGraphReadScope ReadScope { get; }
    internal IRelationalConnection Connection => ReadScope.Connection;

    internal MySqlGraphRuntimeFacts RuntimeFacts => _runtimeFacts
        ?? throw new InvalidOperationException("Native session qualification has not completed.");

    /// <summary>Releases the graph session lease; the executor cleans readers/workspaces first.</summary>
    public ValueTask DisposeAsync() => _borrowed
        ? ValueTask.CompletedTask
        : ReadScope.DisposeAsync();

    /// <summary>Adapts the same read owner for another compatible definition on the actual context.</summary>
    internal MySqlGraphSession ForBinding(
        GraphBinding binding
    )
    {
        binding.Validate();

        if (!ReferenceEquals(binding.Context, Context))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.IncompatibleReadView,
                "Composed graph sources must borrow the same actual Host context.");
        }

        binding.ReferenceProvider.ValidateExecutionAddress(
            binding.ReferenceDomain.StoreAddress,
            ReadScope.NativeConnection,
            RuntimeFacts.Database);

        return new MySqlGraphSession(binding, Execution, ReadScope)
        {
            _runtimeFacts = RuntimeFacts,
            _borrowed = true,
            MutationOwner = MutationOwner,
        };
    }

    /// <summary>Uses the actual mutation frame and its runtime facts without acquiring transaction ownership.</summary>
    internal static async ValueTask<MySqlGraphSession> BorrowAsync(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        CancellationToken cancellationToken
    )
    {
        var owner = await MySqlGraphWorksetContext
            .BorrowAsync(frame, binding, cancellationToken)
            .ConfigureAwait(false);

        return new MySqlGraphSession(binding, owner.Execution, MySqlGraphReadScope.Borrow(owner.Lease))
        {
            _runtimeFacts = owner.RuntimeFacts,
            MutationOwner = frame,
            _borrowed = true,
        };
    }

    /// <summary>Starts qualifying IO inside the caller's existing graph execution clock.</summary>
    internal static async ValueTask<MySqlGraphSession> OpenAsync(
        GraphBinding binding,
        GraphExecutionScope execution,
        bool requireConsistentView,
        CancellationToken cancellationToken
    )
    {
        var readScope = await MySqlGraphReadScope
            .OpenAsync(
                binding,
                execution,
                requireConsistentView,
                cancellationToken)
            .ConfigureAwait(false);

        var session = new MySqlGraphSession(binding, execution, readScope);

        try
        {
            session._runtimeFacts = await MySqlGraphRuntimeFacts
                .ReadAsync(
                    session,
                    cancellationToken)
                .ConfigureAwait(false);

            binding.ReferenceProvider.ValidateExecutionAddress(
                binding.ReferenceDomain.StoreAddress,
                readScope.NativeConnection,
                session._runtimeFacts.Database);

            if (binding.Descriptor.Adjacency is not null)
            {
                await session
                    ._runtimeFacts
                    .RequireCompleteCascadesAsync(session, binding.Descriptor.Adjacency, cancellationToken)
                    .ConfigureAwait(false);
            }

            return session;
        }
        catch (Exception primary)
        {
            try
            {
                await session
                    .DisposeAsync()
                    .ConfigureAwait(false);
            }
            catch (Exception cleanup)
            {
                throw new AggregateException(primary, cleanup);
            }

            throw;
        }
    }

    /// <summary>
    /// Checks the same scope before/after each native stage without acquiring outer transaction authority.
    /// </summary>
    internal void Validate(
        CancellationToken cancellationToken
    )
    {
        if (MutationOwner is { } owner)
        {
            owner.Validate(cancellationToken);
        }
        else
        {
            ReadScope.Validate();
        }

        Execution.Checkpoint(cancellationToken);
    }
}
