namespace Doka.EntityFrameworkCore.Graph;

internal sealed record GraphQueryOrder(
    LambdaExpression Key,
    bool Descending,
    bool AscendingNullsFirst = true,
    ValueConverter? PositionConverter = null
);
