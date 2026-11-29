namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Keeps the predeclared status row separate from native recursion's changing work relation.</summary>
internal sealed record MySqlGraphRecursiveResult(
    bool GraphExists,
    bool SourceExists,
    bool TargetExists,
    bool Reachable,
    bool EndpointIntegrityValid
)
{
    internal bool RequireAnswer()
    {
        if (!GraphExists)
        {
            throw new GraphReferenceException(
                GraphReferenceRole.Graph,
                "The required graph instance is absent from its mapped population.");
        }

        if (!SourceExists
            || !TargetExists)
        {
            throw new GraphReferenceException(
                GraphReferenceRole.Node,
                "A required node is absent from the qualified graph population.");
        }

        if (!EndpointIntegrityValid)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.EndpointIntegrityViolation,
                "A reachable stored edge has a missing or wrong-scope participating endpoint.");
        }

        return Reachable;
    }

    internal static bool Read(
        DbDataReader reader,
        int ordinal,
        IEntityType header,
        string name
    )
    {
        var property = header.FindProperty(name)
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The model is missing a predeclared recursive status property.");

        var mapping = property.GetRelationalTypeMapping();
        GraphModelValidator.ValidateSelectedMapping(property, mapping);

        return MySqlGraphValueReader.ReadValue(reader, ordinal, mapping) is bool value
            ? value
            : throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "A native recursive status value does not match its mapped boolean property.");
    }
}
