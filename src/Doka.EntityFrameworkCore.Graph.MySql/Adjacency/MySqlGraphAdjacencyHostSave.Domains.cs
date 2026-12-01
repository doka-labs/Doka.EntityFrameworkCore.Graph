namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphAdjacencyHostSave
{
    /// <summary>Shares native old/final domain resolution with optional live-index maintenance.</summary>
    internal async ValueTask<IReadOnlyList<GraphInstanceKey>> DomainsAsync(
        GraphHostMutationPlan.EntrySnapshot entry,
        GraphHostAdjacencyBinding selected,
        GraphBinding binding,
        CancellationToken cancellationToken,
        GraphHostProofSaveAttempt? attempt = null
    )
    {
        if (attempt is null
            && _inputDomains.TryGetValue((entry, selected), out var cached))
        {
            return cached;
        }

        var keys = await ResolveDomainsAsync(entry, selected, binding, attempt, cancellationToken)
            .ConfigureAwait(false);

        if (attempt is null)
        {
            Retain(checked(1L + keys.Count));
            _inputDomains.Add((entry, selected), keys);
        }

        return keys;
    }

    private async ValueTask<IReadOnlyList<GraphInstanceKey>> ResolveDomainsAsync(
        GraphHostMutationPlan.EntrySnapshot entry,
        GraphHostAdjacencyBinding selected,
        GraphBinding binding,
        GraphHostProofSaveAttempt? attempt,
        CancellationToken cancellationToken
    )
    {
        var source = selected.Source;

        if (binding.Descriptor.FixedInstanceKey is { } fixedKey)
        {
            return [fixedKey];
        }

        var key = source.GraphKey;
        var inherited = key is null;
        key ??= GraphSourceScope.OwnerRole(source)
                .KeyBinding
            ?? throw Invalid("The selected Host source has no complete scope or owner key.");

        var components = DomainComponents(entry, selected, key, attempt);

        var value = MySqlGraphHostProofStore.ComposeDomain(key, components);

        if (!inherited)
        {
            // A moved original needs both old and new envelopes before EF can change its scope.
            if (attempt is null
                && entry.State is EntityState.Modified)
            {
                var old = OriginalComponents(entry, selected, key);

                return ExactParts(key, old, components)
                    ? [Instance(binding, value)]
                    : [Instance(binding, MySqlGraphHostProofStore.ComposeDomain(key, old)), Instance(binding, value)];
            }

            return [Instance(binding, value)];
        }

        var current = await OwnResolutionAsync(binding, source, value, cancellationToken)
            .ConfigureAwait(false);

        if (attempt is null
            && entry.State is EntityState.Modified)
        {
            var old = OriginalComponents(entry, selected, key);

            if (!ExactParts(key, old, components))
            {
                // WHY: Owner moves can span two graph domains. Both actual parent closures
                // must be held before EF changes the inherited original's foreign key.
                var previous = await OwnResolutionAsync(
                        binding,
                        source,
                        MySqlGraphHostProofStore.ComposeDomain(key, old),
                        cancellationToken)
                    .ConfigureAwait(false);

                return Combine(previous, current);
            }
        }

        return current;
    }

    // WHY: Domain coordinates carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
    // object.
    private static object?[] DomainComponents(
        GraphHostMutationPlan.EntrySnapshot entry,
        GraphHostAdjacencyBinding selected,
        GraphKeyDescriptor key,
        GraphHostProofSaveAttempt? attempt
    )
    {
        var components = new object?[key.Components.Count];

        for (var index = 0; index < components.Length; index++)
        {
            var component = key.Components[index];
            components[index] = component.Property is { } property
                ? DomainValue(entry, selected, property.Metadata, attempt)
                : component.Literal!.Value;
        }

        return components;
    }

    // WHY: A domain coordinate carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as object.
    private static object? DomainValue(
        GraphHostMutationPlan.EntrySnapshot entry,
        GraphHostAdjacencyBinding selected,
        IProperty property,
        GraphHostProofSaveAttempt? attempt
    )
    {
        var actual = selected.Properties.GetValueOrDefault(property)
            ?? throw Invalid("The selected Host source has no actual alias for its domain coordinate.");

        if (attempt is null
            && entry.State is not EntityState.Deleted
            && entry.IsUnknown(actual))
        {
            throw Invalid("An unknown graph domain requires qualified parent protection before Host persistence.");
        }

        return attempt is not null
            ? entry.FinalValue(actual, attempt)
            : entry.Value(actual, original: entry.State is EntityState.Deleted);
    }

    // WHY: Domain coordinates carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
    // object.
    private static object?[] OriginalComponents(
        GraphHostMutationPlan.EntrySnapshot entry,
        GraphHostAdjacencyBinding selected,
        GraphKeyDescriptor key
    )
    {
        var components = new object?[key.Components.Count];

        for (var index = 0; index < components.Length; index++)
        {
            var component = key.Components[index];
            components[index] = component.Property is { } property
                ? entry.Value(selected.Properties[property.Metadata], original: true)
                : component.Literal!.Value;
        }

        return components;
    }

    private GraphInstanceKey[] Combine(
        IReadOnlyList<GraphInstanceKey> previous,
        IReadOnlyList<GraphInstanceKey> current
    )
    {
        Retain(checked(previous.Count + current.Count));
        var combined = new GraphInstanceKey[checked(previous.Count + current.Count)];

        for (var index = 0; index < previous.Count; index++)
        {
            combined[index] = previous[index];
        }

        for (var index = 0; index < current.Count; index++)
        {
            combined[previous.Count + index] = current[index];
        }

        return combined;
    }

    private async ValueTask<IReadOnlyList<GraphInstanceKey>> OwnResolutionAsync(
        GraphBinding binding,
        GraphSourceDescriptor source,
        object value,
        CancellationToken cancellationToken
    )
    {
        var resolution = await MySqlGraphFeatureProtection
            .ResolveDomainsAsync(
                _scope,
                binding,
                source,
                GraphSourceKey.FromTracked(
                    GraphSourceScope.OwnerRole(source)
                        .KeyBinding!.CanonicalType,
                    value),
                cancellationToken)
            .ConfigureAwait(false);

        var reserved = false;

        try
        {
            Retain(1);
            reserved = true;
            _resolutions.Add(resolution);
        }
        catch (Exception primary)
        {
            _scope.Boundary.RecordPrimary(primary);
            var failure = GraphReadCleanup.Capture(resolution, primary);

            if (reserved)
            {
                _reserved--;
                failure = MySqlGraphMutationCleanup.Release(_scope.Boundary, _scope.Execution, 1, failure);
            }

            GraphReadCleanup.Throw(failure);

            throw;
        }

        return resolution.Domains;
    }

    private static Dictionary<IProperty, object?> ReadAddress(
        GraphHostMutationPlan.EntrySnapshot entry,
        GraphHostAdjacencyBinding selected,
        GraphHostProofSaveAttempt? attempt,
        bool original
    )
    {
        var locator = selected.Source.Metadata.FindPrimaryKey()
                ?.Properties
            ?? throw Invalid("A Host adjacency source has no complete physical primary key.");

        var values = new Dictionary<IProperty, object?>(locator.Count);

        // WHY: Address checks locator in stored order and stops at the first invalid coordinate.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < locator.Count; index++)
        {
            var property = locator[index];
            var actual = selected.Properties.GetValueOrDefault(property)
                ?? throw Invalid("An actual Host entry cannot project the selected physical source address.");

            values.Add(
                property,
                attempt is null
                    ? entry.Value(actual, original)
                    : entry.FinalValue(actual, attempt));
        }

        return values;
    }

    private static bool ExactParts(
        GraphKeyDescriptor? key,
        object?[] first,
        IReadOnlyList<object?> second
    )
    {
        if (first.Length != second.Count)
        {
            return false;
        }

        for (var index = 0; index < first.Length; index++)
        {
            var mapping = key
                ?.Components[index]
                .Property
                ?.Metadata
                .GetRelationalTypeMapping();

            var converter = mapping?.Converter;
            var left = converter is null
                ? first[index]
                : converter.ConvertToProvider(first[index]);

            var right = converter is null
                ? second[index]
                : converter.ConvertToProvider(second[index]);

            if (!ProviderEquals(left, right))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ProviderEquals(
        object? first,
        object? second
    ) => (first, second) switch
    {
        (null, null) => true,
        (string a, string b) => string.Equals(a, b, StringComparison.Ordinal),
        (byte[] a, byte[] b) => a
            .AsSpan()
            .SequenceEqual(b),
        (byte
            or sbyte
            or short
            or ushort
            or int
            or uint
            or long
            or ulong
            or decimal
            or Guid
            or DateTime
            or DateTimeOffset
            or TimeSpan
            or bool
            or float
            or double, not null) => first.Equals(second),
        _ => ReferenceEquals(first, second),
    };
}
