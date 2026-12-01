namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Owns physical auxiliary closure independently of logical and ordinary B membership.</summary>
internal static partial class MySqlGraphFeatureProtection
{
    /// <summary>Acquires every actual physical owner and child range before publishing this closure.</summary>
    internal static ValueTask<Protection> AcquireAsync(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphInstanceKey graphOperand,
        IReadOnlyList<GraphSourceDescriptor> requiredSources,
        CancellationToken cancellationToken
    ) => Protection.CreateAsync(frame, binding, graphOperand, requiredSources, cancellationToken);

    /// <summary>Creates a selected-source capability whose ranges are acquired only for actual owner inputs.</summary>
    internal static Protection Bounded(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphInstanceKey graphOperand
    ) => Protection.CreateBounded(frame, binding, graphOperand);

    /// <summary>Resolves all native domains of one frozen auxiliary owner input, including real absence.</summary>
    internal static ValueTask<DomainResolution> ResolveDomainsAsync(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphSourceDescriptor source,
        GraphSourceKey typedOwnerModel,
        CancellationToken cancellationToken
    ) => DomainResolution.ResolveAsync(frame, binding, source, typedOwnerModel, cancellationToken);

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    private static object?[] ReadParts(
        GraphKeyDescriptor key,
        MySqlGraphPhysicalSource.Page page,
        int row
    )
    {
        var parts = new object?[key.Components.Count];

        for (var index = 0; index < parts.Length; index++)
        {
            var component = key.Components[index];
            parts[index] = component.Property is { } property
                ? MySqlGraphProjection.Snapshot(property.Metadata, page.Value(row, property.Metadata))
                : component.Literal!.Value;
        }

        return parts;
    }

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    private static object?[] Snapshot(
        GraphKeyDescriptor key,
        GraphKeyValue value
    )
    {
        var parts = value.Split(key);

        for (var index = 0; index < parts.Length; index++)
        {
            var component = key.Components[index];
            parts[index] = component.Property is { } property
                ? MySqlGraphProjection.Snapshot(property.Metadata, parts[index])
                : GraphHostProofValueSnapshots.Snapshot(component.NativeMapping!.Comparer, parts[index]);
        }

        return parts;
    }

    private static void RequireBinding(
        MySqlGraphMutationScope frame,
        GraphBinding binding
    )
    {
        frame.Validate(frame.Execution.CancellationToken);

        if (!ReferenceEquals(frame.Binding, binding))
        {
            frame.RequireHostBinding(binding);
        }

        binding.Validate();
    }

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private sealed record Domain(
        object Value,
        object?[] Parts
    );
}
