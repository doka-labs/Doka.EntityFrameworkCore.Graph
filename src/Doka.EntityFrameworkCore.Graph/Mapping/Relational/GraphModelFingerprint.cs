namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Writes the provider-neutral parts of a native model fingerprint.</summary>
internal static class GraphModelFingerprint
{
    /// <summary>Resolves every convention entity whose native facts belong to the fingerprint.</summary>
    internal static IConventionEntityType[] Entities(
        GraphModelDescriptor descriptor,
        IReadOnlyModel model,
        IReadOnlyList<IReadOnlyProperty> selected
    )
    {
        var names = descriptor
            .Sources
            .Select(source => source.Metadata.Name)
            .Concat(
                descriptor.HostReadProofs.Count == 0
                    ? Enumerable.Empty<string>()
                    : selected.Select(property => property.DeclaringType.Name))
            .Concat(
                descriptor
                    .Sources
                    .Where(source => source.PrivateProofs is not null)
                    .Select(source => GraphConstraintReconciler.ProofEntityName(descriptor.Identity, source.Path)))
            .Concat(descriptor.Workset.InstalledObservedEntities.Select(entity => entity.Name))
            .Concat(descriptor.Workset.InstalledResultStorageEntities.Select(entity => entity.Name))
            .Concat(descriptor.Adjacency?.Tables.Select(table => table.EntityName) ?? [])
            .Distinct(StringComparer.Ordinal);

        if (descriptor.PrivateInstanceProofs is not null)
        {
            names = names.Append(GraphConstraintReconciler.ProofEntityName(descriptor.Identity, null));
        }

        return names

            // WHY: The type pattern binds the checked value directly; an 'as' cast would hide the type test.
            // ReSharper disable once ReplaceConditionalExpressionWithNullCoalescing
            .Select(name => model.FindEntityType(name) is IConventionEntityType entity
                ? entity
                : throw new GraphMappingException(
                    GraphMappingFailureReason.NativeFacetUnsupported,
                    "A native fingerprint must inspect the original convention model."))
            .ToArray();
    }

    internal static void AppendIndexes(
        StringBuilder builder,
        GraphProviderModelFacts facts
    )
    {
        foreach (var index in facts
            .Indexes
            .OrderBy(index => index.EntityName, StringComparer.Ordinal)
            .ThenBy(index => index.IsPrincipalKey)
            .ThenBy(index => index.Name, StringComparer.Ordinal))
        {
            Add(builder, index.EntityName);
            Add(builder, index.Name);
            Add(builder, index.IsPrincipalKey.ToString(CultureInfo.InvariantCulture));
            Add(builder, index.IsUnique.ToString(CultureInfo.InvariantCulture));
            Add(builder, index.SupportsLeftPrefix.ToString(CultureInfo.InvariantCulture));
            Add(builder, index.HasPrefixLengths.ToString(CultureInfo.InvariantCulture));
            Add(builder, index.HasUnsupportedOptions.ToString(CultureInfo.InvariantCulture));
            Add(builder, index.Reason);
            Add(builder, string.Join("\0", index.Properties));
            Add(
                builder,
                index.Descending is null
                    ? null
                    : string.Join(
                        ",",
                        index.Descending
                            .Select(value => value.ToString(CultureInfo.InvariantCulture))));

            Add(
                builder,
                index.PrefixLengths is null
                    ? null
                    : string.Join(
                        ",",
                        index.PrefixLengths
                            .Select(value => value.ToString(CultureInfo.InvariantCulture))));

            Add(builder, index.Filter);
            Add(builder, index.FullText.ToString(CultureInfo.InvariantCulture));
            Add(builder, index.Spatial.ToString(CultureInfo.InvariantCulture));
            Add(builder, index.WithoutOverlaps.ToString(CultureInfo.InvariantCulture));
        }
    }

    internal static void AppendChecks(
        StringBuilder builder,
        IConventionEntityType[] entities
    )
    {
        foreach (var check in entities
            .SelectMany(entity => entity.GetCheckConstraints())
            .Where(check => check.ModelName.StartsWith("DGCK_", StringComparison.Ordinal)
                || check.ModelName.StartsWith("DGAC_", StringComparison.Ordinal)
                || check.ModelName.StartsWith("DGCL_", StringComparison.Ordinal))
            .OrderBy(check => check.ModelName, StringComparer.Ordinal))
        {
            Add(builder, check.ModelName);
            Add(builder, check.Name);
            Add(builder, check.Sql);
        }
    }

    internal static void Add(
        StringBuilder builder,
        string? value
    )
    {
        if (value is null)
        {
            builder.Append("-;");

            return;
        }

        builder
            .Append(value.Length.ToString(CultureInfo.InvariantCulture))
            .Append(':')
            .Append(value)
            .Append(';');
    }
}
