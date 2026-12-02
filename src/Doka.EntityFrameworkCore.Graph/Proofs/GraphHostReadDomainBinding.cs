namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Links one actual writer entry to an existing definition and its old/current domain projection.</summary>
internal sealed class GraphHostReadDomainBinding
{
    internal GraphHostReadDomainBinding(
        GraphModelDescriptor definition,
        GraphHostReadProofDescriptor proof,
        GraphHostReadDependencyDescriptor dependency,
        IReadOnlyDictionary<IProperty, IProperty> properties,
        IReadOnlyList<IProperty> selectedWriteProperties,
        GraphSourceDescriptor? source = null,
        GraphKeyDescriptor? inputKey = null,
        IReadOnlyList<GraphSourceDescriptor>? sourceScope = null
    )
    {
        Definition = definition;
        Proof = proof;
        Dependency = dependency;
        Source = source;
        InputKey = inputKey ?? dependency.DomainKey;
        SourceScope = sourceScope is null
            ? Array.Empty<GraphSourceDescriptor>()

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            : Array.AsReadOnly(sourceScope.ToArray());

        Properties = new ReadOnlyDictionary<IProperty, IProperty>(
            properties.ToDictionary(pair => pair.Key, pair => pair.Value));

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        SelectedWriteProperties = Array.AsReadOnly(selectedWriteProperties.ToArray());
    }

    internal GraphModelDescriptor Definition { get; }
    internal GraphHostReadProofDescriptor Proof { get; }
    internal GraphHostReadDependencyDescriptor Dependency { get; }

    /// <summary>Gets the exact covered source or mapped owner; null identifies an explicit dependency.</summary>
    internal GraphSourceDescriptor? Source { get; }

    /// <summary>Gets actual row coordinates; inherited scopes capture the canonical parent identity first.</summary>
    internal GraphKeyDescriptor InputKey { get; }

    /// <summary>Gets the exact compiled source-to-structural-owner chain, without inheriting proof coverage.</summary>
    internal IReadOnlyList<GraphSourceDescriptor> SourceScope { get; }

    /// <summary>Requires native parent-domain resolution when this variable source has no own scope column.</summary>
    internal bool RequiresOwnerResolution => Source is { GraphKey: null }
        && Definition.FixedInstanceKey is null;

    /// <summary>Gets only this binding's consumed write slots, projected to the actual entry's aliases.</summary>
    internal IReadOnlyList<IProperty> SelectedWriteProperties { get; }

    /// <summary>Maps declared slots to the actual entry's slots; missing aliases cannot authorize a
    /// projection.</summary>
    internal IReadOnlyDictionary<IProperty, IProperty> Properties { get; }

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    /// <summary>Projects every canonical coordinate through this binding's actual property aliases.</summary>
    /// <typeparam name="TState">The caller's finite value reader state.</typeparam>
    /// <param name="state">The existing frozen row or input state.</param>
    /// <param name="read">Reads one actual property; the caller retains snapshot and unknown-value rules.</param>
    /// <returns>All components in the existing canonical key order, including explicit literals.</returns>
    internal object?[] ProjectComponents<TState>(
        TState state,
        Func<TState, IProperty, object?> read
    )
    {
        ArgumentNullException.ThrowIfNull(read);
        var key = InputKey;
        var components = new object?[key.Components.Count];

        for (var index = 0; index < components.Length; index++)
        {
            var component = key.Components[index];

            if (component.Property is { } property)
            {
                if (!Properties.TryGetValue(property.Metadata, out var actual))
                {
                    throw GraphHostProofSavePlan.Invalid(
                        "An actual Host row cannot project every declared domain coordinate.");
                }

                components[index] = read(state, actual);
            }
            else
            {
                components[index] = component.Literal!.Value;
            }
        }

        return components;
    }
}
