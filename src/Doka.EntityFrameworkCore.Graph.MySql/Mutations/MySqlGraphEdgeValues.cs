namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Compares shared detached data claims through actual protected native MySQL columns.</summary>
internal static class MySqlGraphEdgeValues
{
    /// <summary>Checks supplied detached claims without changing their owned lifetime.</summary>
    /// <param name="claims">The current detached data claims.</param>
    extension(
        GraphMutationValues.Claims claims
    )
    {
        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        /// <summary>Compares the actual current original through its mapped native columns and parameters.</summary>
        /// <param name="protection">The current native write-protection owner.</param>
        /// <param name="original">The protected original whose complete locator is retained.</param>
        /// <param name="cancellationToken">Cancels forward command and row reading.</param>
        /// <returns>Whether the stored original satisfies every supplied claim.</returns>
        internal async ValueTask<bool> MatchesAsync(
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

                // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter does
                // not block; the async overload would only add a state machine per cell.
                // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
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
        /// <param name="protection">The current native write-protection owner.</param>
        /// <param name="original">The protected original checked without changing its identity.</param>
        /// <param name="cancellationToken">Cancels forward comparison work.</param>
        /// <returns>The asynchronous comparison or its explicit data-conflict rejection.</returns>
        internal async Task RequireMatchAsync(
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
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
