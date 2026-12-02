namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Separates ordered access paths from whole-tuple identity uniqueness.</summary>
internal sealed record GraphIndexRequirement(
    IConventionEntityType EntityType,
    IReadOnlyList<IConventionProperty> Properties,
    IReadOnlyList<bool> Descending,
    bool IsUnique,
    bool CreateWhenMissing,
    string Purpose
)
{
    /// <summary>Adds one ordered requirement unless the same native tuple and direction already exists.</summary>
    internal static void AddTo(
        List<GraphIndexRequirement> indexes,
        IConventionEntityType entity,
        IReadOnlyList<IConventionProperty> properties,
        ReadOnlyCollection<bool> descending,
        bool unique,
        bool createWhenMissing,
        string purpose
    )
    {
        if (properties.Count == 0)
        {
            return;
        }

        var directions = descending.Count == 0
            ? Array.AsReadOnly(new bool[properties.Count])
            : descending;

        if (indexes.Any(index => index.EntityType == entity
            && index.IsUnique == unique
            && index.Properties.SequenceEqual(properties)
            && index.Descending.SequenceEqual(directions)))
        {
            return;
        }

        indexes.Add(new GraphIndexRequirement(entity, properties, directions, unique, createWhenMissing, purpose));
    }
}
