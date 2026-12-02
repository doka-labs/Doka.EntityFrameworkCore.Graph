namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns exact private workspace key and foreign-key reconciliation for every native provider.</summary>
internal static class GraphWorksetModelLayout
{
    private static readonly string[] s_legacyNodeRoles = ["Visited", "Current", "Next"];

    /// <summary>Preserves the indexed reference layout or an exact operation-local sequence identity.</summary>
    internal static void Apply(
        IConventionModel model,
        GraphBoundDefinition definition,
        Func<IReadOnlyList<IReadOnlyProperty>, bool> eligible,
        Func<string, Exception> invalid
    )
    {
        if (definition.Declaration.Workset is null)
        {
            return;
        }

        var prefix = GraphWorksetDescriptor.Name(definition.Identity);
        var query = model.FindEntityType(prefix + ":Node")!;
        var layout = Qualify(query, eligible);

        if (layout is { ScopeKeyed: true, IdentityKeyed: true })
        {
            return;
        }

        var owner = model.FindEntityType(prefix + ":Owner")!;
        var scope = ScopeColumns(query, layout);
        var legacy = s_legacyNodeRoles
            .Select(role => model.FindEntityType(prefix + ":" + role)!)
            .ToArray();

        var children = layout.ScopeKeyed
            ? legacy
            : legacy
                .Concat(
                    GraphWorksetDescriptor.InstalledResultEntitiesFor(definition))

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();

        foreach (var row in children)
        {
            foreach (var foreign in row
                .GetForeignKeys()
                .Where(key => key.PrincipalEntityType == owner)
                .ToArray())
            {
                row.RemoveForeignKey(foreign);
            }
        }

        var ownerKey = KeyOwner(owner, scope, invalid);

        foreach (var row in children)
        {
            KeyChild(row, scope, owner, ownerKey, invalid);
        }

        foreach (var name in LogicalScope(query))
        {
            owner.FindProperty(name)!.SetIsNullable(false);

            foreach (var row in children)
            {
                row.FindProperty(name)!.SetIsNullable(false);
            }
        }
    }

    private static IConventionKey KeyOwner(
        IConventionEntityType owner,
        IReadOnlyList<string> scope,
        Func<string, Exception> invalid
    )
    {
        var ownerKey = owner.SetPrimaryKey(
                scope
                    .Select(name => owner.FindProperty(name)!)
                    .ToArray())
            ?? throw invalid("The qualified operation owner identity could not be declared.");

        foreach (var old in owner
            .GetKeys()
            .Where(key => key != ownerKey)
            .ToArray())
        {
            owner.RemoveKey(old);
        }

        return ownerKey;
    }

    /// <summary>Keys one workspace row by operation scope and sequence and binds it to its owner.</summary>
    private static void KeyChild(
        IConventionEntityType row,
        IReadOnlyList<string> scope,
        IConventionEntityType owner,
        IConventionKey ownerKey,
        Func<string, Exception> invalid
    )
    {
        // WHY: The existing globally unique operation token isolates this workspace. Full
        // G/K values remain stored and compared natively, without an impossible text key.
        var identity = scope
            .Append("Sequence")
            .Select(name => row.FindProperty(name)!)
            .ToArray();

        var primary = row.SetPrimaryKey(identity)
            ?? throw invalid("The qualified sequence identity could not be declared.");

        foreach (var old in row
            .GetKeys()
            .Where(key => key != primary)
            .ToArray())
        {
            row.RemoveKey(old);
        }

        foreach (var index in row
            .GetIndexes()
            .Where(index => index.IsUnique
                && index.Properties[^1].Name == "Sequence")
            .ToArray())
        {
            row.RemoveIndex(index);
        }

        var foreign = row.AddForeignKey(
                scope
                    .Select(name => row.FindProperty(name)!)
                    .ToArray(),
                ownerKey,
                owner,
                setComponentConfigurationSource: true)
            ?? throw invalid("The exact operation-owner relationship could not be declared.");

        foreign.SetIsRequired(true);
        foreign.SetDeleteBehavior(DeleteBehavior.Cascade);
    }

    /// <summary>Qualifies complete model tuples through the selected provider's existing native authority.</summary>
    internal static GraphWorksetIdentityLayout Qualify(
        IReadOnlyEntityType row,
        Func<IReadOnlyList<IReadOnlyProperty>, bool> eligible
    )
    {
        var scope = LogicalScope(row);
        var scopeKeyed = eligible(
            scope
                .Append("Sequence")
                .Select(name => row.FindProperty(name)!)
                .ToArray());

        var identityKeyed = scopeKeyed
            && eligible(
                scope
                    .Concat(Columns(row, "K"))
                    .Select(name => row.FindProperty(name)!)
                    .ToArray());

        return new GraphWorksetIdentityLayout(scopeKeyed, identityKeyed);
    }

    /// <summary>Names the exact declared physical owner scope without omitting any stored graph value.</summary>
    internal static string[] ScopeColumns(
        IReadOnlyEntityType row,
        GraphWorksetIdentityLayout layout
    ) => layout.ScopeKeyed
        ? LogicalScope(row)
        : ["OperationId"];

    /// <summary>Names the complete identity chosen for the ordinary private frontier rows.</summary>
    internal static string[] RowIdentityColumns(
        IReadOnlyEntityType row,
        GraphWorksetIdentityLayout layout
    ) => ScopeColumns(row, layout)
        .Concat(
            layout.IdentityKeyed
                ? Columns(row, "K")
                : ["Sequence"])

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static string[] LogicalScope(
        IReadOnlyEntityType row
    ) => ["OperationId", .. Columns(row, "G")];

    private static string[] Columns(
        IReadOnlyEntityType row,
        string prefix
    ) => row
        .GetProperties()
        .Where(property => property.Name.StartsWith(prefix, StringComparison.Ordinal)
            && int.TryParse(property.Name.AsSpan(prefix.Length), out _))
        .OrderBy(property => int.Parse(property.Name.AsSpan(prefix.Length), CultureInfo.InvariantCulture))
        .Select(property => property.Name)

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();
}
