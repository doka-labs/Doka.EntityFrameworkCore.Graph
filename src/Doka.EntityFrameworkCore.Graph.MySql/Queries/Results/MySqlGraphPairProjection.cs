namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Copies bounded canonical pairs while retaining the native source for composition.</summary>
internal sealed class MySqlGraphPairProjection
{
    internal const int InlineLimit = 8;

    internal MySqlGraphPairProjection(
        int count,
        int direction
    )
    {
        Count = count;
        Direction = direction;
    }

    internal int Count { get; }
    internal int Direction { get; }
    internal (string Source, string Target, int Side)[]? Rows { get; private set; }

    internal async Task ReadAsync(
        MySqlDataReader reader,
        CancellationToken cancellationToken
    )
    {
        if (!await reader
                .NextResultAsync(cancellationToken)
                .ConfigureAwait(false)
            || reader.FieldCount != 3)
        {
            throw Invalid("The native projection omitted the bounded pair result.");
        }

        var rows = new (string, string, int)[Count];

        for (var index = 0; index < Count; index++)
        {
            if (!await reader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invalid("The native reader returned fewer pairs than its projection receipt.");
            }

            var side = reader.GetInt32(2);
            if (side is not (0 or 1)
                || (Direction != 2 && side != Direction))
            {
                throw Invalid("The native pair conflicts with its direction receipt.");
            }

            rows[index] = (reader.GetString(0), reader.GetString(1), side);
        }

        if (await reader
            .ReadAsync(cancellationToken)
            .ConfigureAwait(false))
        {
            throw Invalid("The native reader returned more pairs than its projection receipt.");
        }

        Rows = rows;
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
