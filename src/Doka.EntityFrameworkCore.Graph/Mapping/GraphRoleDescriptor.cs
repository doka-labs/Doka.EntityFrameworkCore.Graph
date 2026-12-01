namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Preserves a qualified closed role, expression and explicit presence semantics.</summary>
internal sealed class GraphRoleDescriptor
{
    internal GraphRoleDescriptor(
        GraphRoleKind kind,
        IReadOnlyList<GraphPropertyDescriptor> properties,
        string? name = null,
        LambdaExpression? expression = null,
        string? relatedSource = null,
        Type? valueType = null,
        GraphConstantValue? constant = null,
        GraphRoleFlags flags = GraphRoleFlags.None,
        string? navigationName = null,
        GraphKeyDescriptor? keyBinding = null
    )
    {
        Kind = kind;

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        Properties = Array.AsReadOnly(properties.ToArray());
        Name = name;
        Expression = expression;
        RelatedSource = relatedSource;
        ValueType = valueType;
        Constant = constant;
        Flags = flags;
        NavigationName = navigationName;
        KeyBinding = keyBinding;
    }

    internal GraphRoleKind Kind { get; }
    internal IReadOnlyList<GraphPropertyDescriptor> Properties { get; }
    internal string? Name { get; }
    internal LambdaExpression? Expression { get; }
    internal string? RelatedSource { get; }
    internal Type? ValueType { get; }
    internal GraphConstantValue? Constant { get; }
    internal GraphRoleFlags Flags { get; }
    internal string? NavigationName { get; }
    internal GraphKeyDescriptor? KeyBinding { get; }

    internal GraphRoleDescriptor Rebind(
        IModel model
    ) => new(
        Kind,
        Properties
            .Select(property => property.Rebind(model))
            .ToArray(),
        Name,
        Expression,
        RelatedSource,
        ValueType,
        Constant,
        Flags,
        NavigationName,
        KeyBinding?.Rebind(model));
}
