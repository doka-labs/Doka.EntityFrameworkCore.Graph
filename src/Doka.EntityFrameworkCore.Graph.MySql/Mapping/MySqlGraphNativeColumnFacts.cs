namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Reads bounded typed native column facts without changing schema or selecting family policy.</summary>
internal static partial class MySqlGraphNativeColumnFacts
{
    // WHY: One bounded UNION avoids per-column round trips without letting a large model
    // produce an unbounded SQL statement and parameter collection.
    private const int MaximumBatch = 64;

    /// <summary>Reads the exact deduplicated addresses borrowed by an existing graph read session.</summary>
    internal static ValueTask<Column[]> ReadAsync(
        MySqlGraphSession session,
        IReadOnlyList<Address> addresses,
        CancellationToken cancellationToken
    ) => ReadCoreAsync(new MySqlGraphNativeMetadataReader(session), addresses, cancellationToken);

    /// <summary>Uses the same catalog reader on an existing native lease and its execution clock.</summary>
    internal static ValueTask<Column[]> ReadAsync(
        MySqlGraphSessionLease lease,
        GraphExecutionScope execution,
        IReadOnlyList<Address> addresses,
        CancellationToken cancellationToken
    ) => ReadCoreAsync(new MySqlGraphNativeMetadataReader(lease, execution), addresses, cancellationToken);

    /// <summary>Preserves the first mutation failure and records secondary disposal on its existing boundary.</summary>
    internal static ValueTask<Column[]> ReadAsync(
        MySqlGraphMutationScope scope,
        IReadOnlyList<Address> addresses,
        CancellationToken cancellationToken
    ) => ReadCoreAsync(new MySqlGraphNativeMetadataReader(scope), addresses, cancellationToken);

    /// <summary>Reads fresh source domains under the caller's actual scalar observation and held locator.</summary>
    internal static ValueTask<ProtectedColumns> ReadProtectedAsync(
        MySqlGraphMutationScope frame,
        MySqlGraphMutationScope.NativeObservation observation,
        GraphBinding definition,
        GraphSourceDescriptor source,
        MySqlGraphNativeLocator locator,
        IReadOnlyList<IProperty> properties,
        CancellationToken cancellationToken
    ) => ProtectedColumns.ReadSourceAsync(
        frame,
        observation,
        definition,
        source,
        locator,
        properties,
        cancellationToken);

    /// <summary>Reuses the private qualifier's actual metadata loan and its one fresh column read.</summary>
    internal static ValueTask<ProtectedColumns> ReadProtectedAsync(
        MySqlGraphMutationScope frame,
        MySqlGraphMutationScope.NativeObservation observation,
        GraphBinding definition,
        GraphPrivateProofSchema.Binding binding,
        MySqlGraphPhysicalSource.Range heldRange,
        IReadOnlyList<IProperty> properties,
        CancellationToken cancellationToken
    ) => ProtectedColumns.ReadPrivateAsync(
        frame,
        observation,
        definition,
        binding,
        heldRange,
        properties,
        cancellationToken);

    private static void RequireObservation(
        MySqlGraphMutationScope frame,
        MySqlGraphMutationScope.NativeObservation observation,
        MySqlGraphNativeLocator locator,
        MySqlGraphPhysicalSource.Range? range,
        IEntityType metadata,
        CancellationToken cancellationToken
    )
    {
        if (range is null)
        {
            observation.RequireScalarCurrent(frame, cancellationToken);
        }
        else
        {
            observation.RequireMetadataCurrent(frame, range, metadata, cancellationToken);
        }

        locator.RequireCurrent(frame, metadata);
    }

    private static void RequireDefinition(
        MySqlGraphMutationScope frame,
        GraphBinding definition,
        CancellationToken cancellationToken
    )
    {
        frame.Validate(cancellationToken);
        definition.ValidateReferenceAddress();

        if (!ReferenceEquals(definition.Context, frame.Lease.Context)
            || !ReferenceEquals(definition.Descriptor.Workset.Model, frame.Lease.Context.Model))
        {
            throw Unsupported("Protected native facts require their actual current graph context and model.");
        }

        if (!ReferenceEquals(frame.Binding, definition))
        {
            frame.RequireHostBinding(definition);
        }
    }

    private static GraphPrivateProofSchema.Binding Canonical(
        GraphBinding definition,
        GraphPrivateProofSchema.Binding binding
    )
    {
        var canonical = GraphPrivateProofSchema.Bind(definition.Descriptor, binding.Owner);

        if (!ReferenceEquals(canonical.Storage, binding.Storage)
            || !ReferenceEquals(canonical.Source.Metadata, binding.Source.Metadata)
            || !canonical.Address.SequenceEqual(binding.Address)
            || !canonical.Components.SequenceEqual(binding.Components))
        {
            throw Unsupported("The private domain request differs from its actual shared schema binding.");
        }

        return canonical;
    }

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    private static GraphQueryException Unsupported(
        string message
    ) => new(GraphQueryFailureReason.UnsupportedCombination, message);

    /// <summary>Identifies one actual physical column; null schema retains native DATABASE() semantics.</summary>
    internal readonly record struct Address(
        string? Schema,
        string Table,
        string ColumnName
    );

    /// <summary>Retains observed server facets without interpreting them as ownership or persistence proof.</summary>
    internal sealed record Column(
        string ColumnType,
        string DataType,
        bool Nullable,
        string? CharacterSet,
        string? Collation,
        long? Length,
        int? Precision,
        int? Scale,
        int? TimePrecision,
        IReadOnlyList<string>? FiniteMembers = null,
        IReadOnlyList<string>? NativeFiniteMemberHex = null
    );
}
