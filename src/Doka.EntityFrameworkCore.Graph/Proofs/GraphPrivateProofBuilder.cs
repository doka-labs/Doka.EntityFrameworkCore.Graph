namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes explicitly selected private version or incarnation proof components.</summary>
/// <remarks>
/// Suitable host proof roles remain available. Qualification rejects conflicting
/// assignments instead of silently overriding them. Private storage preserves the
/// role's declared protection, including relevant mapped values in associated tables.
/// All relevant graph and host writers must coordinate atomic proof maintenance.
/// This builder declares no such coordination mechanism by itself.
/// </remarks>
[PublicAPI]
public sealed class GraphPrivateProofBuilder
{
    private readonly GraphPrivateProofDeclaration _declaration;

    internal GraphPrivateProofBuilder(
        GraphPrivateProofDeclaration declaration
    )
    {
        _declaration = declaration;
    }

    /// <summary>Selects private storage for the owning role's version proof component.</summary>
    /// <returns>This private proof configuration builder.</returns>
    /// <remarks>
    /// This does not narrow protection to the original row or create a global revision.
    /// A conflicting mapped host version is a qualification error, not an override.
    /// </remarks>
    public GraphPrivateProofBuilder Version()
    {
        _declaration.Version = true;

        return this;
    }

    /// <summary>Selects private storage for the owning role's incarnation proof component.</summary>
    /// <returns>This private proof configuration builder.</returns>
    /// <remarks>
    /// Reusing an address after deletion or rollback must not make an old proof valid
    /// for a different incarnation. The required strategy remains provider-qualified.
    /// </remarks>
    public GraphPrivateProofBuilder Incarnation()
    {
        _declaration.Incarnation = true;

        return this;
    }

    /// <summary>Maps the explicitly selected private proof components to a store table.</summary>
    /// <param name="name">The table name qualified with the role's native address components.</param>
    /// <param name="schema">The optional native schema name.</param>
    /// <returns>This private proof configuration builder.</returns>
    /// <remarks>
    /// Model qualification checks names, complete identity, conflicting ownership,
    /// native types, constraints, and indexes. Migrations create the declared schema.
    /// Existing objects require explicit protected initialization; version reads remain
    /// read-only. Selecting this table neither initializes data nor adds host properties.
    /// A private configuration must select at least one proof component and a complete table mapping.
    /// </remarks>
    public GraphPrivateProofBuilder ToTable(
        string name,
        string? schema = null
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        if (_declaration.TableName is not null
            && (!StringComparer.Ordinal.Equals(_declaration.TableName, name)
                || !StringComparer.Ordinal.Equals(_declaration.Schema, schema)))
        {
            throw new InvalidOperationException("Private proof storage cannot select conflicting table mappings.");
        }

        _declaration.TableName = name;
        _declaration.Schema = schema;

        return this;
    }
}

/// <summary>Retains explicit private proof components and table identity without initialization or data IO.</summary>
internal sealed class GraphPrivateProofDeclaration
{
    internal bool Version { get; set; }
    internal bool Incarnation { get; set; }
    internal string? TableName { get; set; }
    internal string? Schema { get; set; }
    internal GraphPrivateProofDeclaration Clone() => (GraphPrivateProofDeclaration)MemberwiseClone();
}
