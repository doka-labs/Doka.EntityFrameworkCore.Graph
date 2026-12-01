namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Bounds stored finite text without reordering or reconstructing its native values.</summary>
internal static partial class MySqlGraphFiniteTextFacetReader
{
    /// <summary>Reads only a complete ENUM/SET literal list and its bounded character-domain attributes.</summary>
    internal static bool TryRead(
        ReadOnlySpan<char> storeType,
        out MySqlFiniteTextFacet facet
    )
    {
        var escaped = new Reader(storeType, true);
        var literal = new Reader(storeType, false);
        var escapedValid = escaped.TryRead(out var first);
        var literalValid = literal.TryRead(out var second);

        if (!escapedValid
            && !literalValid)
        {
            facet = default;

            return false;
        }

        if (escapedValid && literalValid)
        {
            if (!StringComparer.OrdinalIgnoreCase.Equals(first.DeclaredCharacterSet, second.DeclaredCharacterSet)
                || !StringComparer.OrdinalIgnoreCase.Equals(first.DeclaredCollation, second.DeclaredCollation))
            {
                facet = default;

                return false;
            }

            // WHY: Model construction has no session SQL-mode evidence. The largest legal
            // interpretation preserves every possible source value without choosing a mode.
            facet = first with { MaximumCharacters = Math.Max(first.MaximumCharacters, second.MaximumCharacters) };

            return true;
        }

        facet = escapedValid
            ? first
            : second;

        return true;
    }

    /// <summary>Compares a model declaration with complete native values, independent of catalog rendering.</summary>
    internal static bool EquivalentMembers(
        string expected,
        bool set,
        IReadOnlyList<string> members
    )
    {
        var escaped = new Reader(expected.AsSpan(), true, comparison: members);

        if (escaped.TryRead(out _)
            && escaped.IsSet == set
            && escaped.MembersMatch)
        {
            return true;
        }

        var literal = new Reader(expected.AsSpan(), false, comparison: members);

        return literal.TryRead(out _) && literal.IsSet == set && literal.MembersMatch;
    }

    /// <summary>Reads complete kind/count from fixed catalog grammar, independently of possibly lossy labels.</summary>
    internal static bool TryReadCatalog(
        string declaration,
        out bool set,
        out int count
    )
    {
        var reader = new Reader(declaration.AsSpan(), true, catalog: true);
        var valid = reader.TryRead(out _);
        set = reader.IsSet;
        count = reader.MemberCount;

        return valid
            && count > 0
            && count
            <= (set
                ? 64
                : 65535);
    }
}
