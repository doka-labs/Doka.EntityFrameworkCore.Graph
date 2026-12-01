namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphModelFactSelection
{
    /// <summary>Selects the actual row-sharing inputs used by EF's optional-dependent presence condition.</summary>
    internal static IReadOnlyList<IReadOnlyProperty> ImplicitPresenceProperties(
        IReadOnlyEntityType entity
    )
    {
        var condition = ImplicitPresence(entity);

        if (condition.Required.Count == 0)
        {
            return condition.AnyNonNull.Count == 0
                ? Array.Empty<IReadOnlyProperty>()
                : condition.AnyNonNull;
        }

        return condition.AnyNonNull.Count == 0
            ? condition.Required
            : Array.AsReadOnly(
                condition
                    .Required
                    .Concat(condition.AnyNonNull)

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray());
    }

    /// <summary>Preserves EF's required conjunction and nullable alternatives at their sole fact owner.</summary>
    internal static PresenceCondition ImplicitPresence(
        IReadOnlyEntityType entity
    )
    {
        if (entity.FindDiscriminatorProperty() is not null
            || entity.FindPrimaryKey() is null
            || entity.GetRootType() != entity
            || entity.GetMappingStrategy() is "TPC"
            || StoreObjectIdentifier.Create(entity, StoreObjectType.Table) is not { } table)
        {
            return s_emptyPresence;
        }

        if (entity
            .FindRowInternalForeignKeys(table)
            .All(static key => !key.IsUnique))
        {
            return s_emptyPresence;
        }

        var principals = new HashSet<IReadOnlyEntityType>();
        var optional = new Dictionary<IReadOnlyEntityType, bool>();

        if (!IsOptional(entity))
        {
            return s_emptyPresence;
        }

        AddPrincipals(entity);
        var nonKey = entity
            .GetProperties()
            .Where(property => !property.IsPrimaryKey()
                && property.GetColumnName(table) is not null)
            .ToArray();

        var unshared = nonKey
            .Where(property => principals.All(principal => principal
                .GetProperties()
                .All(candidate => candidate.GetColumnName(table) != property.GetColumnName(table))))
            .ToArray();

        var required = nonKey
            .Where(property => !property.IsNullable)
            .ToArray();

        var alternatives = unshared.Length > 0 && unshared.All(property => property.IsNullable)
            ? unshared
            : [];

        return required.Length == 0 && alternatives.Length == 0
            ? s_emptyPresence
            : new PresenceCondition(Array.AsReadOnly(required), Array.AsReadOnly(alternatives));

        bool IsOptional(
            IReadOnlyEntityType current
        )
        {
            if (optional.TryGetValue(current, out var captured))
            {
                return captured;
            }

            // WHY: Cold convention capture must not create or finalize a relational model.
            // EF propagates optionality through the actual unique row-internal FK graph;
            // any required path from a present principal keeps this population required.
            optional.Add(current, false);
            var links = current
                .FindRowInternalForeignKeys(table)
                .Where(key => key.IsUnique)
                .ToArray();

            var result = links.Length > 0
                && links.All(key => !key.IsRequiredDependent
                    || IsOptional(key.PrincipalEntityType));

            optional[current] = result;

            return result;
        }

        void AddPrincipals(
            IReadOnlyEntityType current
        )
        {
            foreach (var link in current
                .FindRowInternalForeignKeys(table)
                .Where(key => key.IsUnique))
            {
                if (principals.Add(link.PrincipalEntityType))
                {
                    AddPrincipals(link.PrincipalEntityType);
                }
            }
        }
    }

    /// <summary>Describes mapped presence inputs; native producers qualify their actual facts separately.</summary>
    internal sealed record PresenceCondition(
        IReadOnlyList<IReadOnlyProperty> Required,
        IReadOnlyList<IReadOnlyProperty> AnyNonNull
    );
}
