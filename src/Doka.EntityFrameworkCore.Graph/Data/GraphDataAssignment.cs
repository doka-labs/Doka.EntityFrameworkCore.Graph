namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Exposes finite assignment facts to the compiler without a public object-valued roles API.</summary>
internal abstract record GraphDataAssignment(
    GraphPropertySelection Destination,
    LambdaExpression? Input,
    bool IsOptional,
    GraphConstantDeclaration? Constant
);
