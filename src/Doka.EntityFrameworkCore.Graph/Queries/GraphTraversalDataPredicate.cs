namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains an explicit mapped host-data admission predicate without compiling it in process.</summary>
internal sealed record GraphTraversalDataPredicate(
    Type EntityType,
    LambdaExpression Predicate
);
