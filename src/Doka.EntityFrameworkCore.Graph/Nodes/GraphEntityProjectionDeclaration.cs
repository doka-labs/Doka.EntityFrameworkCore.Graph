namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Keeps host entity projection and participation applicability independent.</summary>
internal sealed record GraphEntityProjectionDeclaration(
    Type EntityType,
    LambdaExpression Expression,
    LambdaExpression? AppliesTo,
    bool IsOptional
);
