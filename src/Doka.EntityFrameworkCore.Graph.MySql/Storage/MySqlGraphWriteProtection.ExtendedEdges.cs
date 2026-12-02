namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphWriteProtection
{
    internal async ValueTask<MySqlGraphNativeColumnFacts.ProtectedColumns> BulkColumnsAsync(
        GraphSourceDescriptor source,
        IReadOnlyList<IProperty> properties,
        CancellationToken cancellationToken
    )
    {
        Validate();
        var locator = RequireSourceLocator(source);
        MySqlGraphNativeColumnFacts.ProtectedColumns? columns = null;

        try
        {
            using var observation = Frame.BeginNativeScalarObservation(cancellationToken);
            columns = await MySqlGraphNativeColumnFacts
                .ReadProtectedAsync(
                    Frame,
                    observation,
                    _binding,
                    source,
                    locator,
                    properties,
                    cancellationToken)
                .ConfigureAwait(false);

            return columns;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(GraphReadCleanup.Capture(columns, primary));

            throw;
        }
    }

    internal static async ValueTask<MySqlGraphWriteProtection> GeneratedAsync<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphMutationScope frame,
        GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        MySqlGraphNativeProofGuard? guard,
        Action<MySqlGraphWriteProtection> acquired,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var protection = await CreateAsync(
                frame,
                request.Binding.HostBinding,
                request.Binding.GraphInstance,
                request,
                AcquisitionKind.Local,
                cancellationToken,
                guard,
                acquired: acquired)
            .ConfigureAwait(false);

        // WHY: A generated key has no address before insertion. Protect the original
        // population before consuming its native producer or publishing any new identity.
        await protection
            .LockPhysicalScopesAsync(cancellationToken)
            .ConfigureAwait(false);

        await protection
            .PrepareGeneratedEndpointsAsync(request, cancellationToken)
            .ConfigureAwait(false);

        return protection;
    }

    /// <summary>Uses the same protected endpoint admission for each independent original in a bounded batch.</summary>
    internal async Task PrepareGeneratedEndpointsAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        From = await RequireNodeAsync(request.SourceCarrier, cancellationToken)
            .ConfigureAwait(false);

        To = await RequireNodeAsync(request.TargetCarrier, cancellationToken)
            .ConfigureAwait(false);

        var kind = request.Binding.ResolveKind(request.Structure);
        _ = GraphArcSet.Create(
            Descriptor.Rules,
            kind,
            await SameNodeAsync(From, To, cancellationToken)
                .ConfigureAwait(false));
    }

    /// <summary>Restores only endpoint witnesses actually acquired by this same protected batch owner.</summary>
    internal void UseGeneratedEndpoints(
        ProtectedRow from,
        ProtectedRow to
    )
    {
        Validate();

        if (!_rows.Contains(from)
            || !_rows.Contains(to))
        {
            throw Invariant("Generated endpoint witnesses belong to another native mutation owner.");
        }

        From = from;
        To = to;
    }

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    internal async ValueTask<IReadOnlyDictionary<IProperty, object?>?> BindGeneratedValuesAsync(
        GraphSourceDescriptor source,
        EdgeKind kind,
        CancellationToken cancellationToken
    )
    {
        Validate();
        var from = From ?? throw Invariant("A generated creation has no protected source.");
        var to = To ?? throw Invariant("A generated creation has no protected target.");
        var forward = await CanAddressEndpointAsync(source.SourceKey!, from, cancellationToken)
                .ConfigureAwait(false)
            && await CanAddressEndpointAsync(source.TargetKey!, to, cancellationToken)
                .ConfigureAwait(false);

        var backward = kind is EdgeKind.Undirected
            && await CanAddressEndpointAsync(source.SourceKey!, to, cancellationToken)
                .ConfigureAwait(false)
            && await CanAddressEndpointAsync(source.TargetKey!, from, cancellationToken)
                .ConfigureAwait(false);

        if (!forward
            && !backward)
        {
            return null;
        }

        var values = EdgeAddress(
            source,
            forward
                ? from
                : to,
            forward
                ? to
                : from,
            kind);

        if (source.Key!.Properties.Count == 0
            || source.Key.Properties.Any(property =>
                !values.ContainsKey(property.Metadata)
                && source.CreationProperties.All(creation =>
                    !(ReferenceEquals(creation.Property.Metadata, property.Metadata)
                        && creation.CanOmitForNativeInsert))))
        {
            return null;
        }

        if (source.Metadata.FindDiscriminatorProperty() is { } discriminator)
        {
            values[discriminator] = source.Metadata.GetDiscriminatorValue()
                ?? throw Invariant("The generated source has no actual discriminator.");
        }

        return values;
    }

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    internal async ValueTask<ProtectedRow> ReadGeneratedOriginalAsync(
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?> locator,
        EdgeKind kind,
        CancellationToken cancellationToken
    )
    {
        var original = await CaptureReadbackAsync(source, locator, cancellationToken)
                .ConfigureAwait(false)
            ?? throw Invariant("The exact native returned original does not participate in this graph.");

        var table = SourceWitnesses.ModelTable(source.Metadata);
        (_hostOriginalAddresses ??= new Dictionary<object?[], OriginalAddress>(ReferenceEqualityComparer.Instance)).Add(
            original.Values,
            new OriginalAddress(table, locator, null, null));

        await RequireOriginalAddressAsync(source, original.Root, original.Values, cancellationToken)
            .ConfigureAwait(false);

        await RequireClaimedStructureAsync(original, kind, cancellationToken)
            .ConfigureAwait(false);

        return original;
    }

    internal ValueTask<ProtectedRow?> ReloadOriginalAsync(
        ProtectedRow original,
        CancellationToken cancellationToken
    ) => CaptureReadbackAsync(
        original.Source,
        MySqlGraphSourceQuery
            .Locator(original.Source)
            .ToDictionary(property => property, original.Value),
        cancellationToken);
}
