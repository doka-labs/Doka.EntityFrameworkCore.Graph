namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphWriteProtection
{
    internal bool HasBoundedFeatures => _features is { IsBounded: true };

    /// <summary>Selects feature metadata without draining unrelated graph owners or auxiliary ranges.</summary>
    internal Task PrepareFeaturesAsync(
        CancellationToken cancellationToken
    )
    {
        Frame.Validate(cancellationToken);
        Validate();

        if (_features is null
            && Descriptor.Sources.Any(source => GraphSourceScope.IsAuxiliary(source.Kind)))
        {
            _features = MySqlGraphFeatureProtection.Bounded(Frame, _binding, GraphKey);
        }

        return Task.CompletedTask;
    }

    internal ValueTask<MySqlGraphNativeProtectionRead.Prefix> AcquireFeatureOwnerRangeAsync(
        GraphSourceDescriptor child,
        GraphSourceKey owner,
        CancellationToken cancellationToken
    ) => (_features ?? throw Invariant("The actual affected feature closure was not selected."))
        .AcquireOwnerRangeAsync(child, owner, cancellationToken);

    /// <summary>Protects every actual contribution of this owner before feature writes may dispatch.</summary>
    internal async Task PrepareOwnerFeaturesAsync(
        ProtectedRow owner,
        CancellationToken cancellationToken
    )
    {
        await PrepareFeaturesAsync(cancellationToken)
            .ConfigureAwait(false);

        using var borrowed = BorrowVersionScope();
        using var features = new MySqlGraphFeatureSource(borrowed);
        using var current = OpenFeatureOwner(borrowed, owner);
        using var page = await current
            .ReadAsync(2, cancellationToken)
            .ConfigureAwait(false);

        if (page is null)
        {
            return;
        }

        // WHY: PrepareOwnerFeaturesAsync walks Descriptor.Sources in stored order, completing each native operation
        // before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < Descriptor.Sources.Count; index++)
        {
            var source = Descriptor.Sources[index];

            if (!StringComparer.Ordinal.Equals(source.OwnerPath, owner.Source.Path))
            {
                continue;
            }

            // WHY: Owner-prefix acquisition recursively locks physical descendants, including
            // currently nonparticipating rules. It never expands generated time occurrences.
            using var child = await features
                .OpenOwnedAsync(source, page, 0, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    internal async Task PreparePotentialOwnerFeaturesAsync(
        GraphSourceDescriptor source,
        Func<IProperty, object?> value,
        CancellationToken cancellationToken
    )
    {
        if (Descriptor.Sources.All(child => !StringComparer.Ordinal.Equals(child.OwnerPath, source.Path)))
        {
            return;
        }

        GraphSourceKey owner;

        if (source.Kind is GraphSourceKind.Edge
            && !Descriptor.IsMultigraph)
        {
            var child = Descriptor.Sources.First(candidate =>
                StringComparer.Ordinal.Equals(candidate.OwnerPath, source.Path));

            var key = GraphSourceScope.OwnerRole(child)
                    .KeyBinding
                ?? throw Invariant("The potential simple owner's child has no declared canonical owner key.");

            owner = await (_features ?? throw Invariant("The bounded feature source closure is absent."))
                .PotentialSimpleOwnerAsync(source, key.CanonicalType, value, cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            var identity = source.Key ?? throw Invariant("The potential owner has no complete canonical key.");
            owner = GraphSourceKey.FromTracked(
                identity.CanonicalType,
                MySqlGraphProjection.Compose(
                    identity,
                    identity
                        .Components
                        .Select(component =>
                            component.Property is { } property
                                ? value(property.Metadata)
                                : component.Literal!.Value)
                        .ToArray()));
        }

        // WHY: PreparePotentialOwnerFeaturesAsync walks Descriptor.Sources in stored order, completing each native
        // operation before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < Descriptor.Sources.Count; index++)
        {
            var child = Descriptor.Sources[index];

            if (StringComparer.Ordinal.Equals(child.OwnerPath, source.Path))
            {
                await AcquireFeatureOwnerRangeAsync(child, owner, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    /// <summary>Opens exactly the actual persisted owner; the borrowed facade grants no new transaction.</summary>
    internal CurrentSource OpenFeatureOwner(
        MaintenanceScope borrowed,
        ProtectedRow owner
    )
    {
        Validate();

        if (!ReferenceEquals(borrowed.Protection, this)
            || !_rows.Contains(owner))
        {
            throw Invariant("A feature point requires its genuine protected owner in this same native frame.");
        }

        var address = MySqlGraphSourceQuery
            .Locator(owner.Source)
            .ToDictionary(property => property, owner.Value);

        var root = BindCurrentAddress(owner.Source, address);

        // WHY: CurrentSource owns this fresh root. The original ProtectedRow and its decoder remain borrowed.
        return new CurrentSource(borrowed, owner.Source, root);
    }

    /// <summary>Recaptures one actual page row as a retained current physical point in this same owner.</summary>
    internal async ValueTask<ProtectedRow> CaptureFeaturePageRowAsync(
        CurrentPage page,
        int ordinal,
        CancellationToken cancellationToken
    )
    {
        page.RequireRow(page.Owner, page[ordinal]);

        if (!ReferenceEquals(page.Owner.Protection, this))
        {
            throw Invariant("The feature page belongs to another actual native owner.");
        }

        var address = MySqlGraphSourceQuery
            .Locator(page.Source)
            .ToDictionary(
                property => property,
                property => page.Root.Value(page[ordinal], property));

        return await CaptureReadbackAsync(page.Source, address, cancellationToken)
                .ConfigureAwait(false)
            ?? throw Invariant("The actual feature page row disappeared before current point capture.");
    }

    /// <summary>Resolves only actual canonical parent points of a frozen affected feature input.</summary>
    internal async ValueTask<CurrentSource?> OpenFeatureParentsAsync(
        MaintenanceScope borrowed,
        GraphSourceDescriptor child,
        GraphSourceKey owner,
        CancellationToken cancellationToken
    )
    {
        Validate();

        if (!ReferenceEquals(borrowed.Protection, this))
        {
            throw Invariant("The feature parent lookup belongs to another native owner.");
        }

        var prefixes = await (_features ?? throw Invariant("The feature source closure is absent."))
            .AcquireParentRangesAsync(child, owner, cancellationToken)
            .ConfigureAwait(false);

        if (prefixes.Count == 0)
        {
            return null;
        }

        if (prefixes.Count != 1)
        {
            throw Invariant("The affected canonical owner resolves to several actual physical parent rows.");
        }

        var parent = GraphSourceScope
            .Resolve(Descriptor, child)[1];

        var row = Expression.Parameter(parent.Metadata.ClrType, "affectedFeatureOwner");
        var predicate = MySqlGraphCanonicalIdentity.FeatureOwnerValue(
            Descriptor,
            parent,
            row,
            GraphSourceScope.OwnerRole(child),
            owner,
            source => borrowed
                .OpenSource(source)
                .CurrentQuery());

        return borrowed.OpenFeatureSource(
            parent,
            MaintenanceScope
                .RequiredProperties(parent)
                .Concat(
                    parent
                        .Roles
                        .SelectMany(role => role.Properties)
                        .Select(property => property.Metadata))
                .Distinct()
                .ToArray(),
            Expression.Lambda(predicate, row),
            nativeAddress: prefixes[0]);
    }
}
