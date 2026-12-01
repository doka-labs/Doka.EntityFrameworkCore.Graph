namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Retains only consumed finite capacity and explicit native domain tokens.</summary>
internal readonly record struct MySqlFiniteTextFacet(
    int MaximumCharacters,
    string? DeclaredCharacterSet,
    string? DeclaredCollation
);
