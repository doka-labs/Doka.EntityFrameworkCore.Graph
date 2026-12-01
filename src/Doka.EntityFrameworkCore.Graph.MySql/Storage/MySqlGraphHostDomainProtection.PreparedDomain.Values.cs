namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphHostDomainProtection
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    private sealed partial class PreparedDomain
    {
        private static MySqlGraphNativeReadDependency.RowInputs? NativeBatch(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            IReadOnlyList<SourceAddress> addresses,
            int offset,
            int count
        )
        {
            if (count == 0)
            {
                return null;
            }

            var first = addresses[offset].NativeInputs;
            first?.RequireCurrent(frame, binding.Descriptor);

            for (var index = 1; index < count; index++)
            {
                var current = addresses[offset + index].NativeInputs;

                if (first is null
                    && current is null)
                {
                    continue;
                }

                if (first is null
                    || current is null)
                {
                    throw Invariant("A source snapshot batch cannot mix decoded and genuine native address inputs.");
                }

                first.RequireSameSourcePage(current);
            }

            return first;
        }

        private static async ValueTask<object?[]> ReadValuesAsync(
            MySqlGraphMutationScope frame,
            Func<IQueryable<object?[]>> prepare,
            MySqlGraphNativeReadDependency.RowInputs? nativeInputs,
            CancellationToken cancellationToken
        )
        {
            MySqlGraphRows<object?[]>? rows = null;
            MySqlGraphMutationScope.NativeObservation? processing = null;
            object?[]? values = null;
            Exception? failure = null;

            try
            {
                if (nativeInputs is not null)
                {
                    processing = frame.BeginNativeScalarObservation(cancellationToken);

                    if (!ReferenceEquals(nativeInputs.Frame, frame))
                    {
                        throw Invariant("The native source address belongs to another actual mutation frame.");
                    }

                    nativeInputs.RequireCurrent();
                    rows = await MySqlGraphRows<object?[]>
                        .ReadDependencyAsync(
                            prepare(),
                            frame.Execution,
                            2,
                            nativeInputs.Dependency,
                            processing.Value,
                            cancellationToken)
                        .ConfigureAwait(false);

                    processing.Value.RequireScalarCurrent(frame, cancellationToken);
                }
                else
                {
                    rows = await MySqlGraphRows<object?[]>
                        .ReadAsync(
                            prepare(),
                            frame.Execution,
                            2,
                            frame.Lease,
                            cancellationToken)
                        .ConfigureAwait(false);
                }

                frame.Validate(cancellationToken);

                if (rows is not { Count: 1 }
                    || rows[0][2] is not true)
                {
                    throw Invariant("The ordinary Host snapshot lost its unique captured proof-owner anchor.");
                }

                values = rows[0];
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            var cleanup = GraphReadCleanup.Capture(rows, null);

            if (cleanup is not null)
            {
                failure = MySqlGraphMutationCleanup.Append(frame.Boundary, failure, cleanup);
            }

            if (processing is { } observation)
            {
                try
                {
                    observation.Dispose();
                }
                catch (Exception secondary)
                {
                    failure = MySqlGraphMutationCleanup.Append(frame.Boundary, failure, secondary);
                }
            }

            GraphReadCleanup.Throw(failure);

            return values ?? throw Invariant("The ordinary anchored scalar projection is absent.");
        }
    }
}
