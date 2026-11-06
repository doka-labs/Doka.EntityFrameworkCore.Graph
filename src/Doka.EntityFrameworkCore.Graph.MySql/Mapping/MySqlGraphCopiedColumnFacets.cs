namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Copies authoritative native comparison facets without duplicating inline finite declarations.</summary>
internal static class MySqlGraphCopiedColumnFacets
{
    internal static void Apply(
        IConventionProperty destination,
        GraphNativePropertyFacts source
    )
    {
        MySqlFiniteTextFacet? inline = destination.GetColumnType() is { } columnType
            && MySqlGraphFiniteTextFacetReader.TryRead(columnType.AsSpan(), out var finite)
                ? finite
                : null;

        if ((inline?.DeclaredCollation is { } collation
                && !StringComparer.OrdinalIgnoreCase.Equals(collation, source.Collation))
            || (inline?.DeclaredCharacterSet is { } characterSet
                && source.CharacterSet is { } declaredSet
                && !StringComparer.OrdinalIgnoreCase.Equals(characterSet, declaredSet.Value)))
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.NativeFacetUnsupported,
                "A copied finite column differs from its qualified native comparison domain.");
        }

        // WHY: The retained native declaration already emits its inline facets. Adding the same
        // EF collation again is invalid MySQL DDL; binary sources have no character facts to copy.
        destination.SetCollation(
            inline?.DeclaredCollation is null
                ? source.Collation
                : null);

        foreach (var annotation in destination
            .GetAnnotations()
            .Where(annotation =>
                annotation.Name.Contains("CharSet", StringComparison.Ordinal)
                || annotation.Name.Contains("CharacterSet", StringComparison.Ordinal))
            .ToArray())
        {
            destination.RemoveAnnotation(annotation.Name);
        }

        if (source.CharacterSet is { } charset
            && inline?.DeclaredCharacterSet is null)
        {
            destination.SetAnnotation(charset.AnnotationName, charset.Value);
        }
    }
}
