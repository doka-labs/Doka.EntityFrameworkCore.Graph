namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphPhysicalSource
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    internal sealed partial class Page
    {
        internal static ValueTask<Page?> ReadAsync(
            Range range,
            MySqlGraphMutationScope frame,
            IProperty[] properties,
            IReadOnlyList<object?>? after,
            int maximum,
            IReadOnlyList<MySqlGraphNativeProtectionRead.Comparison> comparisons,
            Page upper,
            CancellationToken cancellationToken
        ) => ReadCoreAsync(
            range,
            frame,
            properties,
            after,
            maximum,
            comparisons,
            null,
            maximumRead: false,
            upper: upper,
            cancellationToken);

        /// <summary>Owns only raw locator cells and the actual native continuation comparison.</summary>
        internal static ValueTask<Page?> ReadMaximumAsync(
            Range range,
            MySqlGraphMutationScope frame,
            IReadOnlyList<object?>? after,
            CancellationToken cancellationToken
        ) => ReadCoreAsync(
            range,
            frame,

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            range.Table.Metadata.FindPrimaryKey()!.Properties.ToArray(),
            after,
            1,
            [],
            null,
            maximumRead: true,
            upper: null,
            cancellationToken);

        internal static ValueTask<Page?> ReadGroupsAsync(
            Range range,
            MySqlGraphMutationScope frame,
            PointBatch points,
            CancellationToken cancellationToken
        ) => ReadCoreAsync(
            range,
            frame,
            points.Properties,
            null,
            points.MaximumRows,
            [],
            points,
            maximumRead: false,
            upper: null,
            cancellationToken);

        private static Page CreatePage(
            Range range,
            MySqlGraphMutationScope frame,
            IProperty[] properties,
            IReadOnlyList<MySqlGraphNativeProtectionRead.Comparison> comparisons,
            PointBatch? points,
            bool maximumRead
        )
        {
            frame.Execution.Retain(1);

            try
            {
                return new Page(
                    range,
                    frame,
                    properties,
                    comparisons.Count,
                    points?.Groups.Length ?? 0,
                    maximumRead);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(
                    MySqlGraphMutationCleanup.Release(
                        frame.Boundary,
                        frame.Execution,
                        1,
                        primary));

                throw;
            }
        }

        /// <summary>Adds one native row and, for a maximum read, its continuation bit.</summary>
        private static void AddRow(
            Page page,
            IProperty[] properties,

            // WHY: The sealed native row limit bounds every physical page this step appends to.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
            int maximum,
            IReadOnlyList<MySqlGraphNativeProtectionRead.Comparison> comparisons,
            PointBatch? points,
            bool maximumRead,
            MySqlDataReader native
        )
        {
            if (page.Count >= maximum)
            {
                throw Invariant("The actual physical page exceeded its sealed native row limit.");
            }

            page.Add(
                native,
                properties.Length
                + comparisons.Count
                + (points is null
                    ? 0
                    : 1),
                points is null
                    ? -1
                    : properties.Length);

            if (maximumRead)
            {
                if (native.FieldCount != properties.Length + page._providerProperties.Length + 1
                    || native.GetName(native.FieldCount - 1) != "__doka_advance")
                {
                    throw Invariant("The native maximum lost its complete locator and continuation bit.");
                }

                page._canAdvance = native.GetBoolean(native.FieldCount - 1);
            }
        }

        /// <summary>Publishes rows only after their actual native producer closes and completes.</summary>
        private static async ValueTask<Page?> ReadCoreAsync(
            Range range,
            MySqlGraphMutationScope frame,
            IProperty[] properties,
            IReadOnlyList<object?>? after,
            int maximum,
            IReadOnlyList<MySqlGraphNativeProtectionRead.Comparison> comparisons,
            PointBatch? points,
            bool maximumRead,
            Page? upper,
            CancellationToken cancellationToken
        )
        {
            range.RequireCurrent(frame);
            MySqlGraphNativeProtectionRead? read = null;
            Page? page = null;
            Exception? failure = null;

            try
            {
                read = true switch
                {
                    _ when points is not null => await range
                        .OpenNativePointsAsync(frame, properties, points.Groups, cancellationToken)
                        .ConfigureAwait(false),
                    _ when maximumRead => await range
                        .OpenNativeMaximumAsync(frame, after, cancellationToken)
                        .ConfigureAwait(false),
                    _ => await range
                        .OpenNativePageAsync(
                            frame,
                            properties,
                            after,
                            maximum,
                            comparisons,
                            upper ?? throw Invariant("The native page has no fresh upper locator."),
                            cancellationToken)
                        .ConfigureAwait(false),
                };

                var native = read.RequireNativeReader();

                while (await read
                    .ReadNativeAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    frame.Execution.AcquireTransition();
                    frame.Validate(cancellationToken);
                    page ??= CreatePage(range, frame, properties, comparisons, points, maximumRead);
                    AddRow(
                        page,
                        properties,
                        maximum,
                        comparisons,
                        points,
                        maximumRead,
                        native);
                }

                frame.Validate(cancellationToken);
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            failure = await MySqlGraphMutationCleanup
                .DisposeAsync(frame.Boundary, read, failure)
                .ConfigureAwait(false);

            if (failure is null)
            {
                try
                {
                    await (read ?? throw Invariant("The actual physical page producer is absent."))
                        .CompleteAsync(cancellationToken)
                        .ConfigureAwait(false);

                    range.RequireCurrent(frame);
                    frame.Validate(cancellationToken);
                }
                catch (Exception completion)
                {
                    failure = completion;
                }
            }

            if (failure is not null)
            {
                failure = MySqlGraphPhysicalSource.Dispose(frame, page, failure);
                GraphReadCleanup.Throw(failure);
            }

            return page;
        }

        /// <summary>Requires one genuine raw maximum on the same actual range and mutation frame.</summary>
        internal void RequireMaximum(
            MySqlGraphMutationScope frame,
            MySqlGraphMutationTable table
        )
        {
            RequireOwner(Range, frame);

            if (!_maximumRead
                || Count != 1
                || !ReferenceEquals(table, Range.Table))
            {
                throw Invariant("The native upper bound is not this actual range's one fresh maximum.");
            }
        }
    }
}
