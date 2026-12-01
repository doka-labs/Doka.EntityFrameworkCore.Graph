namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Borrows the existing query or mutation owner without acquiring or disposing another lease.</summary>
internal readonly struct MySqlGraphWorksetContext
{
    private readonly MySqlGraphSession? _session;
    private readonly MySqlGraphMutationScope? _frame;
    private readonly GraphBinding? _binding;
    private readonly MySqlGraphNativeMetadataReader? _metadata;
    private readonly string? _metadataProjection;

    private MySqlGraphWorksetContext(
        MySqlGraphSession session
    )
    {
        _session = session;
    }

    private MySqlGraphWorksetContext(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        MySqlGraphRuntimeFacts facts
    )
    {
        _frame = frame;
        _binding = binding;
        RuntimeFacts = facts;
    }

    private MySqlGraphWorksetContext(
        MySqlGraphNativeMetadataReader metadata,
        MySqlGraphRuntimeFacts facts,
        string projection
    )
    {
        _metadata = metadata;
        RuntimeFacts = facts;
        WorkspaceIdentity = "native-finite-"
            + Guid
                .NewGuid()
                .ToString("N");

        _metadataProjection = projection;
    }

    private GraphBinding Binding => _session?.Binding ?? _binding ?? throw Uninitialized();
    internal DbContext Context => _metadata?.Context ?? Binding.Context;
    private GraphModelDescriptor Descriptor => Binding.Descriptor;
    internal GraphExecutionScope Execution => _metadata?.Execution ?? _session?.Execution ?? Frame.Execution;
    internal MySqlGraphSessionLease Lease => _metadata?.NativeLease ?? _session?.ReadScope.Lease ?? Frame.Lease;
    internal MySqlGraphRuntimeFacts RuntimeFacts => _session?.RuntimeFacts ?? field ?? throw Uninitialized();

    /// <summary>Gets the graph namespace or a fresh operation-local namespace for a metadata TYPELIB copy.</summary>
    internal string WorkspaceIdentity => field ?? Descriptor.Identity;

    private MySqlGraphMutationScope Frame => _frame ?? throw Uninitialized();

    /// <summary>Uses only a query session which already owns its original read scope and runtime facts.</summary>
    internal static MySqlGraphWorksetContext ForQuery(
        MySqlGraphSession session
    )
    {
        ArgumentNullException.ThrowIfNull(session);

        return session.MutationOwner is { } frame
            ? new MySqlGraphWorksetContext(frame, session.Binding, session.RuntimeFacts)
            : new MySqlGraphWorksetContext(session);
    }

    /// <summary>Borrows one actual selected definition and the mutation owner's existing runtime facts.</summary>
    internal static async ValueTask<MySqlGraphWorksetContext> BorrowAsync(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        CancellationToken cancellationToken
    )
    {
        RequireBinding(frame, binding, cancellationToken);
        var facts = await frame
            .GetRuntimeFactsAsync(cancellationToken)
            .ConfigureAwait(false);

        RequireBinding(frame, binding, cancellationToken);

        return new MySqlGraphWorksetContext(frame, binding, facts);
    }

    /// <summary>Borrows only metadata scratch ownership; this never supplies graph mutation authority.</summary>
    internal static MySqlGraphWorksetContext ForMetadata(
        MySqlGraphNativeMetadataReader owner,
        MySqlGraphRuntimeFacts facts,
        string projection,
        CancellationToken cancellationToken
    )
    {
        owner.Validate(cancellationToken);

        return new MySqlGraphWorksetContext(owner, facts, projection);
    }

    internal void Validate(
        CancellationToken cancellationToken
    )
    {
        if (_metadata is { } metadata)
        {
            metadata.Validate(cancellationToken);
        }
        else if (_session is { } session)
        {
            session.Validate(cancellationToken);
        }
        else
        {
            RequireBinding(Frame, Binding, cancellationToken);
        }
    }

    /// <summary>Requires the same borrowed mutation owner, without converting a query session into one.</summary>
    internal void RequireMutationOwner(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        CancellationToken cancellationToken
    )
    {
        if (!ReferenceEquals(_frame, frame)
            || !ReferenceEquals(_binding, binding))
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "The owned workspace belongs to another actual mutation frame or selected binding.");
        }

        RequireBinding(frame, binding, cancellationToken);
    }

    /// <summary>Keeps the original native rental and transaction checks after the forward clock has expired.</summary>
    internal void ValidateCleanup()
    {
        if (_metadata is { } metadata)
        {
            metadata.NativeLease.ValidateNativeTransaction();
        }
        else if (_session is { } session)
        {
            session.ReadScope.Validate();
        }
        else
        {
            Lease.ValidateNativeTransaction();
        }
    }

    /// <summary>Consumes only this same native producer's genuine nonsuppressed completion.</summary>
    internal async ValueTask<int> ExecuteAsync(
        string sql,
        IReadOnlyList<MySqlGraphParameter>? inputs,
        Action<int>? completed,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);

        if (_metadata is not null)
        {
            return await MySqlGraphCommand
                .ExecuteFiniteMetadataScratchAsync(
                    this,
                    sql,
                    inputs,
                    completed,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (_frame is { } frame)
        {
            return await MySqlGraphCommand
                .ExecuteWorkspaceAsync(
                    frame,
                    sql,
                    inputs,
                    completed,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        var affected = await MySqlGraphCommand
            .ExecuteWorkspaceAsync(
                Lease,
                Execution,
                sql,
                inputs,
                completed,
                cancellationToken)
            .ConfigureAwait(false);

        Validate(cancellationToken);

        return affected;
    }

    internal async ValueTask<int> ExecuteCleanupAsync(
        string sql,
        IReadOnlyList<MySqlGraphParameter>? inputs,
        CancellationToken cleanupCancellationToken
    )
    {
        ValidateCleanup();

        if (_metadata is not null
            && (inputs is { Count: > 0 }
                || !StringComparer.Ordinal.Equals(
                    sql,
                    $$"""DROP TEMPORARY TABLE {{MySqlGraphTemporaryWorkspace.RoleAddress(this, "finite")}}""")))
        {
            throw new InvalidOperationException("Metadata cleanup can drop only its own finite scratch relation.");
        }

        var affected = await MySqlGraphCommand
            .ExecuteCleanupAsync(Lease, sql, inputs, cleanupCancellationToken)
            .ConfigureAwait(false);

        ValidateCleanup();

        return affected;
    }

    /// <summary>Requires the closed native TYPELIB copy or numeric population of this exact scratch relation.</summary>
    internal MySqlGraphNativeMetadataReader RequireFiniteScratch(
        string sql,
        IReadOnlyList<MySqlGraphParameter>? inputs,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        var owner = _metadata ?? throw Uninitialized();
        var address = MySqlGraphTemporaryWorkspace.RoleAddress(this, "finite");
        var create = $$"""
            CREATE TEMPORARY TABLE {{address}} ENGINE=InnoDB ROW_FORMAT=DYNAMIC AS {{_metadataProjection}}
            """;

        if (inputs is not { Count: > 0 }
            && StringComparer.Ordinal.Equals(sql, create))
        {
            return owner;
        }

        var insert = $$"""INSERT INTO {{address}} (`n`,`v`) VALUES """;

        // WHY: This observation is not a generic effect exception. Its only writable population
        // consists of bounded integer pairs in its own scratch table, never arbitrary Host SQL.
        if (inputs is { Count: > 0 }
            || !sql.StartsWith(insert, StringComparison.Ordinal)
            || sql.Length <= insert.Length
            || sql.Length > insert.Length + 128 * 64)
        {
            throw new InvalidOperationException("Metadata scratch cannot acquire graph effect authority.");
        }

        foreach (var character in sql.AsSpan(insert.Length))
        {
            if (!char.IsAsciiDigit(character)
                && character is not ('(' or ')' or ','))
            {
                throw new InvalidOperationException("A finite scratch population requires closed integer pairs.");
            }
        }

        return owner;
    }

    private static void RequireBinding(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        CancellationToken cancellationToken
    )
    {
        frame.Validate(cancellationToken);

        if (!ReferenceEquals(binding, frame.Binding))
        {
            frame.RequireHostBinding(binding);
        }

        if (!ReferenceEquals(binding.Context, frame.Lease.Context))
        {
            throw new InvalidOperationException("The borrowed workset belongs to another actual definition context.");
        }
    }

    private static InvalidOperationException Uninitialized() => new(
        "The borrowed workset context has not been initialized by its actual owner.");
}
