namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Shares native coordinate-family rules independently of the provider lease owner.</summary>
internal abstract partial class GraphRelationalCoordinateReadSession : GraphRelationalReadSession
{
    private Dictionary<IProperty, GraphRelationalCoordinateFacts>? _nativeCoordinates;

    private Dictionary<(GraphModelDescriptor, GraphKeyComponentDescriptor, IProperty?),
        GraphNativeValueFacts>? _workspaceCoordinates;

    /// <summary>Observes an actual source or installed workspace column through the native provider.</summary>
    protected abstract ValueTask<GraphRelationalCoordinateFacts> CaptureNativeCoordinateAsync(
        IProperty property,
        CancellationToken cancellationToken
    );

    /// <summary>Checks retained collation declarations against the observed native equality authority.</summary>
    protected abstract Task ValidateDeclaredCoordinateAsync(
        GraphPropertyDescriptor declaration,
        GraphRelationalCoordinateFacts actual,
        CancellationToken cancellationToken
    );

    /// <summary>Qualifies a literal's native scalar type without inventing a source column.</summary>
    protected abstract ValueTask<GraphRelationalCoordinateFacts> CaptureVirtualCoordinateAsync(
        GraphKeyComponentDescriptor component,
        CancellationToken cancellationToken
    );

    internal override async ValueTask<GraphNativeValueFacts> QualifyWorkspaceCoordinateAsync(
        GraphModelDescriptor definition,
        GraphKeyComponentDescriptor component,
        CancellationToken cancellationToken,
        IProperty? workspaceColumn = null
    )
    {
        Validate(Execution, cancellationToken);
        var cacheKey = (definition, component, workspaceColumn);
        _workspaceCoordinates ??= [];

        if (_workspaceCoordinates.TryGetValue(cacheKey, out var known))
        {
            return known;
        }

        var members = CoordinateFamily(definition, component);
        GraphRelationalCoordinateFacts? selected = null;
        GraphRelationalCoordinateFacts? virtualDomain = null;

        // WHY: Qualify indexed coordinate members sequentially under the caller's cancellation token.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < members.Count; index++)
        {
            var member = members[index];
            var current = member.Property is { } mapped
                ? await PropertyCoordinateAsync(mapped.Metadata, cancellationToken)
                    .ConfigureAwait(false)
                : await CaptureVirtualCoordinateAsync(member, cancellationToken)
                    .ConfigureAwait(false);

            if (member.Property is { } declared)
            {
                await ValidateDeclaredCoordinateAsync(declared, current, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (member.Property is null)
            {
                virtualDomain ??= current;

                if (virtualDomain.EqualityFamily != current.EqualityFamily)
                {
                    throw DomainConflict();
                }

                continue;
            }

            if (selected is not null
                && !SameDomain(selected, current))
            {
                throw DomainConflict();
            }

            selected ??= current;
        }

        if (selected is not null
            && virtualDomain is not null
            && selected.EqualityFamily != virtualDomain.EqualityFamily)
        {
            throw DomainConflict();
        }

        // WHY: Virtual coordinates have no source column collation. When physical family members
        // exist, literals use that native family authority rather than an unrelated database default.
        selected ??= virtualDomain ?? throw DomainConflict();
        var carrier = workspaceColumn?.GetRelationalTypeMapping()
            ?? component.NativeMapping
            ?? throw DomainConflict();

        if (workspaceColumn is not null
            && definition.Workset.IsInstalled)
        {
            var installed = await PropertyCoordinateAsync(workspaceColumn, cancellationToken)
                .ConfigureAwait(false);

            if (!SameDomain(selected, installed))
            {
                throw DomainConflict();
            }
        }

        var result = WorkspaceFacts(carrier, selected);

        _workspaceCoordinates.Add(cacheKey, result);

        return result;
    }

    private static GraphNativeValueFacts WorkspaceFacts(
        RelationalTypeMapping carrier,
        GraphRelationalCoordinateFacts selected
    )
    {
        // WHY: The compiled carrier already joins all declared scalar capacities and codecs. Native
        // catalog observations qualify that declaration and supply actual equality/collation; replacing
        // the carrier by one narrower member would truncate other members during parameter binding.
        return new GraphNativeValueFacts(
            carrier.StoreType,
            carrier.Converter?.ProviderClrType ?? carrier.ClrType,
            carrier.Size,
            carrier.Precision,
            carrier.Scale,
            carrier.IsUnicode,
            selected.Value.Collation,
            carrier.Converter)
        {
            Mapping = carrier,
            CollationSchema = selected.Value.CollationSchema,
            CharacterSet = selected.Value.CharacterSet,
            IsColumnTypeConfigured = true,
        };
    }

    /// <summary>Observes one authorized physical mutation field through the existing native catalog owner.</summary>
    internal async ValueTask<GraphRelationalCoordinateFacts> CapturePhysicalCoordinateAsync(
        GraphModelDescriptor definition,
        IProperty property,
        CancellationToken cancellationToken
    )
    {
        Validate(Execution, cancellationToken);
        if (!ReferenceEquals(property.DeclaringType.Model, Context.Model)
            || GraphRelationalMutationPhysicalSources
                .All(definition)
                .All(source => !source
                    .Metadata
                    .GetProperties()
                    .Contains(property)))
        {
            throw DomainConflict();
        }

        return await PropertyCoordinateAsync(property, cancellationToken)
            .ConfigureAwait(false);
    }

    private async ValueTask<GraphRelationalCoordinateFacts> PropertyCoordinateAsync(
        IProperty property,
        CancellationToken cancellationToken
    )
    {
        _nativeCoordinates ??= [];

        if (_nativeCoordinates.TryGetValue(property, out var facts))
        {
            return facts;
        }

        var captured = await CaptureNativeCoordinateAsync(property, cancellationToken)
            .ConfigureAwait(false);

        Validate(Execution, cancellationToken);
        _nativeCoordinates.Add(property, captured);

        return captured;
    }

    private static bool SameDomain(
        GraphRelationalCoordinateFacts first,
        GraphRelationalCoordinateFacts second
    ) => first.EqualityFamily == second.EqualityFamily && first.CollationIdentity == second.CollationIdentity;

    protected static IReadOnlyList<GraphRelationalColumnAddress> ColumnAddresses(
        IProperty property
    )
    {
        List<GraphRelationalColumnAddress> result = [];

        foreach (var mapping in property.GetTableColumnMappings())
        {
            var table = mapping.TableMapping.Table;
            var address = new GraphRelationalColumnAddress(table.Schema, table.Name, mapping.Column.Name);

            if (!result.Contains(address))
            {
                result.Add(address);
            }
        }

        return result.Count > 0
            ? result
            : throw DomainConflict();
    }

    protected static GraphNativeValueFacts MappedValue(
        RelationalTypeMapping mapping,
        string? collation,
        string? collationSchema = null
    ) => new(
        mapping.StoreType,
        mapping.Converter?.ProviderClrType ?? mapping.ClrType,
        mapping.Size,
        mapping.Precision,
        mapping.Scale,
        mapping.IsUnicode,
        collation,
        mapping.Converter)
    {
        Mapping = mapping,
        CollationSchema = collationSchema,
        IsColumnTypeConfigured = true,
    };
}
