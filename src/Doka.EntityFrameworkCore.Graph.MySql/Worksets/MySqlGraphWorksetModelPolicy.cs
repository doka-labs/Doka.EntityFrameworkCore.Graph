namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Preserves native workspace facets before provider budgeting and checks their actual runtime use.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed partial class MySqlGraphWorksetModelPolicy
    : IConventionSetPlugin
{
    private readonly IRelationalTypeMappingSource _mappings;
    private readonly MySqlGraphModelPolicy _native;

    /// <summary>Creates the narrow native schema convention.</summary>
    public MySqlGraphWorksetModelPolicy(
        IRelationalTypeMappingSource mappings,
        IEnumerable<IGraphProviderModelPolicy> policies
    )
    {
        _mappings = mappings;
        _native = policies
            .OfType<MySqlGraphModelPolicy>()
            .Single();
    }

    /// <inheritdoc />
    public ConventionSet ModifyConventions(
        ConventionSet conventionSet
    )
    {
        ArgumentNullException.ThrowIfNull(conventionSet);

        var hasNative = conventionSet
            .ModelFinalizingConventions
            .OfType<NativeConvention>()
            .Any();

        var hasFinalAddresses = conventionSet
            .ModelFinalizingConventions
            .OfType<FinalAddressConvention>()
            .Any();

        if (hasNative && hasFinalAddresses)
        {
            return conventionSet;
        }

        var index = MySqlGraphConventionOrder.IndexBudgetBoundary(conventionSet);

        if (index < 0)
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.NativeFacetUnsupported,
                "The native workset schema requires the provider's index-budget convention.");
        }

        if (!hasNative)
        {
            conventionSet.ModelFinalizingConventions.Insert(index, new NativeConvention(_mappings, _native));
            index++;
        }

        if (!hasFinalAddresses)
        {
            // WHY: Native budgeting can materialize an FK length after the keyless Address
            // fields were declared. Copy final source facets before immutable Graph capture.
            conventionSet.ModelFinalizingConventions.Insert(index + 1, new FinalAddressConvention(_mappings));
        }

        return conventionSet;
    }

    internal static GraphKeyDescriptor NodeKey(
        GraphModelDescriptor descriptor
    ) => descriptor.Sources
        .First(source => source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
        .Key!;

    internal static GraphKeyDescriptor? GraphKey(
        GraphModelDescriptor descriptor
    ) => descriptor.Sources
        .FirstOrDefault(source => source.GraphKey is not null)
        ?.GraphKey;

    /// <summary>Checks immutable component mappings before creating operation rows or temporary tables.</summary>
    internal static void Validate(
        MySqlGraphSession session
    )
    {
        var descriptor = session.Descriptor;
        var query = descriptor.Workset.Model.FindEntityType(descriptor.Workset.NodeEntityName)
            ?? throw Unsupported("The actual model does not contain its predeclared workset root.");

        ValidateComponents(query, "G", GraphKey(descriptor));
        ValidateComponents(query, "K", NodeKey(descriptor));
    }

    internal static GraphNativePropertyFacts Native(
        GraphPropertyDescriptor property
    )
    {
        var facts = property.NativeFacts;

        if (facts.Count == 0
            || facts.Any(fact => fact.ColumnType is null)
            || facts
                .Select(fact => (fact.ColumnType, fact.Collation, fact.ProviderClrType,
                    fact.MaxLength, fact.Precision, fact.Scale, fact.Unicode, fact.CharacterSet))
                .Distinct()
                .Count()
            != 1)
        {
            throw Unsupported("A workset component has no single qualified native scalar mapping.");
        }

        return facts[0];
    }

    /// <summary>Returns the qualified DYNAMIC full-key budget for the selected native page size.</summary>
    internal static long? MaximumKeyBytes(
        long pageSize
    ) => pageSize switch
    {
        4096 => 768,
        8192 => 1536,
        16384 or 32768 or 65536 => 3072,
        _ => null,
    };

    internal static GraphNativePropertyFacts Native(
        GraphKeyComponentDescriptor component
    )
    {
        if (component.Property is { } property)
        {
            return Native(property);
        }

        var facts = component.NativeValue
            ?? throw Unsupported("A virtual workset coordinate has no qualified native scalar facts.");

        return new GraphNativePropertyFacts(
            string.Empty,
            string.Empty,
            null,
            null,
            null,
            facts.ColumnType,
            facts.Collation,
            facts.ProviderClrType,
            false,
            facts.MaxLength,
            facts.Precision,
            facts.Scale,
            facts.Unicode) { CharacterSet = facts.CharacterSet };
    }

    private static void ValidateComponents(
        IEntityType query,
        string prefix,
        GraphKeyDescriptor? key
    )
    {
        if (key is null)
        {
            return;
        }

        for (var index = 0; index < key.Components.Count; index++)
        {
            var source = key.Components[index];
            var facts = Native(source);
            var target = query.FindProperty(prefix + index.ToString(CultureInfo.InvariantCulture))
                ?? throw Unsupported("A workset component differs from its mapped native source.");

            var mapping = target.GetRelationalTypeMapping();

            // WHY: HasColumnType can supply facets through the relational mapping alone.
            // Virtual literals have no source column and retain their standalone facet contract.
            var dimensions = source.Property is null
                ? (target.GetMaxLength(), target.GetPrecision(), target.GetScale())
                : MySqlGraphModelPolicy.EffectiveDimensions(target, mapping);

            if (target.ClrType != source.ClrType
                || target.IsNullable
                || mapping.Converter?.ProviderClrType != source.Converter?.ProviderClrType
                || dimensions != (facts.MaxLength, facts.Precision, facts.Scale))
            {
                throw Unsupported("A workset component differs from its mapped native source.");
            }
        }
    }

    private static GraphQueryException Unsupported(
        string message
    ) => new(GraphQueryFailureReason.UnsupportedCombination, message);
}
