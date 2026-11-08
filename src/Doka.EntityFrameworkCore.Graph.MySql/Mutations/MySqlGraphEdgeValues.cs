namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Compares shared detached data claims through actual protected native MySQL columns.</summary>
internal static class MySqlGraphEdgeValues
{
    /// <summary>Compares the actual current original through its mapped native columns and parameters.</summary>
    internal static async ValueTask<bool> MatchesAsync(
        this GraphMutationValues.Claims claims,
        MySqlGraphWriteProtection protection,
        MySqlGraphWriteProtection.ProtectedRow original,
        CancellationToken cancellationToken
    )
    {
        claims.RequireCurrent();

        if (claims.Values.Count == 0)
        {
            return true;
        }

        protection.Validate();
        var table = new MySqlGraphMutationTable(
            original.Source.Metadata,
            protection.Frame.Lease.Context.GetService<ISqlGenerationHelper>());

        var locator = original.Source.Metadata.FindPrimaryKey()
                ?.Properties
            ?? throw Invalid("A protected original lost its complete physical identity.");

        var address = new Dictionary<IProperty, object?>(locator.Count);

        // WHY: MatchesAsync appends locator entries directly in their existing traversal order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < locator.Count; index++)
        {
            address.Add(locator[index], original.Value(locator[index]));
        }

        var parameters = new List<MySqlGraphParameter>(claims.Values.Count + locator.Count);
        var claim = table.Match(claims.Values, parameters);
        var where = table.Match(address, parameters);
        RelationalDataReader? reader = null;
        Exception? failure = null;
        var matches = false;

        try
        {
            var actual = await MySqlGraphCommand
                .ReadMappedNativeAsync(
                    protection.Frame,
                    $$"""SELECT ({{claim}}) FROM {{table.Address}} WHERE {{where}} LOCK IN SHARE MODE""",
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            reader = actual.Reader;
            var native = actual.NativeReader
                ?? throw Invalid(
                    "The mapped data comparison has no genuine nonsuppressed native reader.");

            if (!await native
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invalid("The protected original disappeared before its supplied data was checked.");
            }

            protection.Frame.Execution.AcquireTransition();
            matches = !native.IsDBNull(0) && native.GetBoolean(0);

            if (await native
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invalid("The protected original physical identity is not unique.");
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(protection.Frame.Boundary, reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        protection.Validate();

        return matches;
    }

    /// <summary>Requires native equality for explicitly supplied creation claims.</summary>
    internal static async ValueTask RequireMatchAsync(
        this GraphMutationValues.Claims claims,
        MySqlGraphWriteProtection protection,
        MySqlGraphWriteProtection.ProtectedRow original,
        CancellationToken cancellationToken
    )
    {
        if (!await claims
            .MatchesAsync(protection, original, cancellationToken)
            .ConfigureAwait(false))
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.DataConflict,
                "The existing edge does not satisfy its explicitly supplied data claim.");
        }
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
