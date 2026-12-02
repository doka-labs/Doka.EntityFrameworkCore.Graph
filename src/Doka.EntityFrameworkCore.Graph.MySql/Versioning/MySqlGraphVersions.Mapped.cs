namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class MySqlGraphVersions
{
    private static bool HasMappedVersion(
        GraphSourceDescriptor source
    ) => source.Roles.Any(role => role.Kind is GraphRoleKind.Version);

    private static async Task CaptureMappedBeforeAsync(
        MySqlGraphWriteProtection protection,
        GraphVersionRole role,
        GraphKeyValue? key,
        CancellationToken cancellationToken
    )
    {
        var mapped = protection.Descriptor.Sources.Any(HasMappedVersion);
        if (!mapped)
        {
            return;
        }

        protection.MappedVersionBefore ??= role switch
        {
            GraphVersionRole.Edge when protection.Originals.Count == 1 => protection.Originals[0],
            GraphVersionRole.Node when key is GraphSourceKey node => await protection
                .LifecycleNodeAsync(
                    node,
                    before: true,
                    cancellationToken)
                .ConfigureAwait(false),
            GraphVersionRole.Instance => await protection
                .VersionInstanceAsync(cancellationToken)
                .ConfigureAwait(false),
            _ => null,
        };

        if (protection.Descriptor.Sources.Any(source => source.Kind is GraphSourceKind.Instance
            && HasMappedVersion(source)))
        {
            protection.MappedInstanceVersionBefore ??= role is GraphVersionRole.Instance
                ? protection.MappedVersionBefore
                : await protection
                    .VersionInstanceAsync(cancellationToken)
                    .ConfigureAwait(false);
        }
    }

    /// <summary>Verifies the actual Host-owned successor; this method never manufactures a mapped revision.</summary>
    private static async Task VerifyMappedSourceAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphWriteProtection.ProtectedRow? before,
        MySqlGraphWriteProtection.ProtectedRow? after,
        CancellationToken cancellationToken
    )
    {
        if (before is null
            || after is null
            || !HasMappedVersion(before.Source))
        {
            return;
        }

        if (!ReferenceEquals(before.Source, after.Source))
        {
            throw Invalid("A mapped proof successor changed its actual source owner.");
        }

        var version = before
            .Source
            .Roles
            .Single(role => role.Kind is GraphRoleKind.Version)
            .Properties
            .Single()
            .Metadata;

        if (await SameMappedAsync(
                protection,
                version,
                before.NativeValue(version),
                after.NativeValue(version),
                cancellationToken)
            .ConfigureAwait(false))
        {
            throw Invalid("The actual affected Host-owned version did not advance; Graph cannot guess its generator.");
        }

        var incarnation = before
            .Source
            .Roles
            .SingleOrDefault(role => role.Kind is GraphRoleKind.Incarnation)
            ?.Properties
            .Single()
            .Metadata;

        if (incarnation is not null
            && !ReferenceEquals(version, incarnation)
            && !await SameMappedAsync(
                    protection,
                    incarnation,
                    before.NativeValue(incarnation),
                    after.NativeValue(incarnation),
                    cancellationToken)
                .ConfigureAwait(false))
        {
            throw Invalid("A data mutation changed the stable mapped incarnation of its surviving owner.");
        }
    }

    /// <summary>Verifies any surviving mapped instance owner after all actual source statements.</summary>
    internal static async Task VerifyMappedInstanceAsync(
        MySqlGraphWriteProtection protection,
        CancellationToken cancellationToken
    )
    {
        if (protection.MappedInstanceVersionBefore is not { } before)
        {
            return;
        }

        var after = await protection
            .ReloadVersionOwnerAsync(before, cancellationToken)
            .ConfigureAwait(false);

        if (after is not null)
        {
            await VerifyMappedSourceAsync(protection, before, after, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    internal static ValueTask<bool> SameMappedAsync(
        MySqlGraphWriteProtection protection,
        IProperty property,
        object? left,
        object? right,
        CancellationToken cancellationToken
    )
    {
        var facts = protection.Descriptor.NativeFacts?.Properties.SingleOrDefault(fact =>
            fact.EntityName == property.DeclaringType.Name && fact.PropertyName == property.Name);

        var scalar = right ?? left;
        var mapping = scalar is null
            ? property.GetRelationalTypeMapping()
            : MySqlGraphNativeScalarMapping.Create(property, scalar.GetType());

        return MySqlGraphNativeLiteralEquality.MatchMappedAsync(
            protection.Frame,
            mapping,
            facts?.Collation,
            left,
            right,
            cancellationToken);
    }
}
