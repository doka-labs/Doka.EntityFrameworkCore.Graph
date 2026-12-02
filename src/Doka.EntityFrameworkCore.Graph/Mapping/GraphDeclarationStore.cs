namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns the single transient model annotation consumed and removed by finalization.</summary>
internal static class GraphDeclarationStore
{
    internal const string AnnotationName = "Doka:Graph:Declarations";

    internal static IReadOnlyList<GraphDefinitionDeclaration> Get(
        IMutableModel model
    ) => model.FindAnnotation(AnnotationName)
            ?.Value as IReadOnlyList<GraphDefinitionDeclaration>
        ?? [];

    internal static void Set(
        IMutableModel model,
        GraphDefinitionDeclaration declaration
    )
    {
        var definitions = new List<GraphDefinitionDeclaration>(Get(model));
        var index = definitions.FindIndex(item => item.AccessType == declaration.AccessType);

        if (index < 0)
        {
            definitions.Add(declaration);
        }
        else
        {
            definitions[index] = declaration;
        }

        model.SetAnnotation(AnnotationName, definitions.AsReadOnly());
    }
}
