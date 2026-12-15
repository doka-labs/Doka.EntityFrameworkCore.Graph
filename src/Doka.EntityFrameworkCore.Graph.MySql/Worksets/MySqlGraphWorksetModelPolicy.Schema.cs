namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphWorksetModelPolicy
{
    /// <summary>Qualifies physical operation keys against the actual page, charset and component limits.</summary>
    internal static async ValueTask<GraphWorksetIdentityLayout> QualifyIdentityLayoutAsync(
        MySqlGraphSession session,
        CancellationToken cancellationToken
    )
    {
        Validate(session);
        session.Validate(cancellationToken);

        var row = session.Descriptor.Workset.Model.FindEntityType(session.Descriptor.Workset.NodeEntityName)!;
        List<IReadOnlyProperty> scope = [row.FindProperty("OperationId")!];
        var originals = new Dictionary<IReadOnlyProperty, GraphNativePropertyFacts>();
        var graph = GraphKey(session.Descriptor);

        if (graph is not null)
        {
            for (var index = 0; index < graph.Components.Count; index++)
            {
                var property = row.FindProperty("G" + index.ToString(CultureInfo.InvariantCulture))!;
                scope.Add(property);
                originals[property] = Native(graph.Components[index]);
            }
        }

        var identity = new List<IReadOnlyProperty>(scope);
        var node = NodeKey(session.Descriptor);

        for (var index = 0; index < node.Components.Count; index++)
        {
            var property = row.FindProperty("K" + index.ToString(CultureInfo.InvariantCulture))!;
            identity.Add(property);
            originals[property] = Native(node.Components[index]);
        }

        var continuation = scope
            .Append(row.FindProperty("Sequence")!)
            .ToArray();

        var maximumComponents = session.RuntimeFacts.IsMariaDb
            ? 32
            : 16;

        var maximum = MaximumKeyBytes(session.RuntimeFacts.PageSize)
            ?? throw Unsupported("The native page size has no qualified DYNAMIC index-key budget.");

        var mappings = session.Context.GetService<IRelationalTypeMappingSource>();
        var characterWidths = new Dictionary<IReadOnlyProperty, int>();

        foreach (var property in identity.Distinct())
        {
            var mapping = ((IProperty)property).GetRelationalTypeMapping();

            if (mapping.StoreTypeNameBase.ToLowerInvariant() is not ("char" or "varchar"))
            {
                continue;
            }

            characterWidths[property] = await CharacterWidthAsync(
                    session,
                    originals.GetValueOrDefault(property),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        // WHY: The source key may fit while the additional operation UUID and graph scope do not.
        var primaryBytes = MySqlGraphIdentityFacts.FullWidth(identity, mappings, characterWidths);
        var continuationBytes = MySqlGraphIdentityFacts.FullWidth(continuation, mappings, characterWidths);

        var operationBytes = MySqlGraphIdentityFacts.FullWidth(
            new[] { row.FindProperty("OperationId")!, row.FindProperty("Sequence")! },
            mappings);

        if (operationBytes is null
            || operationBytes > maximum)
        {
            throw Unsupported("The native operation and sequence identity has no qualified exact physical key.");
        }

        var scopeKeyed = continuation.Length <= maximumComponents
            && continuationBytes is { } scopeBytes
            && scopeBytes <= maximum;

        var identityKeyed = scopeKeyed
            && identity.Count <= maximumComponents
            && primaryBytes is { } identityBytes
            && identityBytes <= maximum;

        session.Validate(cancellationToken);

        return new GraphWorksetIdentityLayout(scopeKeyed, identityKeyed);
    }

    /// <summary>Qualifies an optional full-value lookup without reducing the stored native coordinate domain.</summary>
    internal static async ValueTask<bool> QualifyResultLookupAsync(
        MySqlGraphSession session,
        IEntityType row,
        IReadOnlyList<string> tuple,
        CancellationToken cancellationToken
    )
    {
        session.Validate(cancellationToken);
        var maximum = MaximumKeyBytes(session.RuntimeFacts.PageSize);

        if (tuple.Count
            > (session.RuntimeFacts.IsMariaDb
                ? 32
                : 16)
            || maximum is null)
        {
            return false;
        }

        var properties = tuple
            .Select(name => (IReadOnlyProperty)row.FindProperty(name)!)
            .ToArray();

        var mappings = session.Context.GetService<IRelationalTypeMappingSource>();
        var characterWidths = new Dictionary<IReadOnlyProperty, int>();

        foreach (var property in properties)
        {
            var mapping = ((IProperty)property).GetRelationalTypeMapping();

            if (mapping.StoreTypeNameBase.ToLowerInvariant() is not ("char" or "varchar"))
            {
                continue;
            }

            GraphNativePropertyFacts? native = null;

            if (property.Name.Length > 1
                && int.TryParse(property.Name.AsSpan(1), out var index))
            {
                var key = true switch
                {
                    _ when property.Name[0] == 'G' => GraphKey(session.Descriptor),
                    _ when property.Name[0] == 'E' => session.Descriptor.Sources
                        .FirstOrDefault(source => source.Kind is GraphSourceKind.Edge)
                        ?.Key,
                    _ => NodeKey(session.Descriptor),
                };

                native = key is not null && index < key.Components.Count
                    ? Native(key.Components[index])
                    : null;
            }

            // WHY: O and K project the same immutable node component across result roles. Share
            // only a positive observation for that exact physical property within this native operation.
            var (observed, width) = session.RuntimeFacts.LookupWidth;

            if (native is null
                || !ReferenceEquals(observed, native))
            {
                width = await CharacterWidthAsync(session, native, cancellationToken, true)
                    .ConfigureAwait(false);

                if (width == 0)
                {
                    return false;
                }

                if (native is { TableName: not null, ColumnName: not null })
                {
                    session.RuntimeFacts.LookupWidth = (native, width);
                }
            }

            characterWidths[property] = width;
        }

        var bytes = MySqlGraphIdentityFacts.FullWidth(properties, mappings, characterWidths);
        session.Validate(cancellationToken);

        return bytes is not null && bytes <= maximum;
    }
}
