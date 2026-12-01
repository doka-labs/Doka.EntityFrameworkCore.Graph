namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphPhysicalSource
{
    internal sealed class PointBatch : IDisposable
    {
        private readonly GraphExecutionScope _execution;
        private readonly long _retained;
        private bool _disposed;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private PointBatch(
            Range range,
            MySqlGraphMutationScope frame,
            IReadOnlyList<IProperty> selected,
            IReadOnlyList<PointGroup> groups,
            long retained,
            int maximumRows
        )
        {
            _execution = frame.Execution;
            _retained = retained;
            MaximumRows = maximumRows;
            Properties = Projection(range, selected);
            var locator = range.Table.Metadata.FindPrimaryKey()!.Properties;
            Groups = new PointGroup[groups.Count];

            for (var index = 0; index < groups.Count; index++)
            {
                var group = groups[index];
                Groups[index] = new PointGroup(
                    Snapshot(group.Forward),
                    group.Reverse is null
                        ? null
                        : Snapshot(group.Reverse));
            }

            object?[] Snapshot(
                IReadOnlyList<object?> values
            )
            {
                var result = new object?[values.Count];

                for (var component = 0; component < result.Length; component++)
                {
                    if (values[component] is PrefixPointInput bound)
                    {
                        result[component] = bound.Snapshot(range, frame, locator[component]);
                    }
                    else if (values[component] is ProviderOperand observed)
                    {
                        if (!ReferenceEquals(observed.Property, locator[component]))
                        {
                            throw Unsupported("A raw point operand requires its exact observed mapped property.");
                        }

                        result[component] = observed.Snapshot(frame);
                    }
                    else
                    {
                        result[component] = MySqlGraphProjection.Snapshot(locator[component], values[component]);
                    }
                }

                return result;
            }
        }

        internal PointGroup[] Groups { get; }
        internal IProperty[] Properties { get; }
        internal int MaximumRows { get; }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            foreach (var group in Groups)
            {
                if (group.Forward is object?[] forward)
                {
                    Array.Clear(forward);
                }

                if (group.Reverse is object?[] reverse)
                {
                    Array.Clear(reverse);
                }
            }

            Array.Clear(Groups);
            _execution.Release(_retained);
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal static PointBatch Create(
            Range range,
            MySqlGraphMutationScope frame,
            IReadOnlyList<IProperty> selected,
            IReadOnlyList<PointGroup> groups
        )
        {
            range.RequireCurrent(frame);

            if (groups.Count is < 1 or > MaximumPointGroups)
            {
                throw Unsupported("A native point lookup requires between one and 64 complete groups.");
            }

            var locator = range.Table.Metadata.FindPrimaryKey()!.Properties;
            var tuples = 0;

            // WHY: Validate each native point group before reserving and copying this finite comparison page.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < groups.Count; index++)
            {
                RequireTuple(groups[index].Forward);
                tuples++;

                if (groups[index].Reverse is { } reverse)
                {
                    RequireTuple(reverse);
                    tuples++;
                }
            }

            // WHY: Repeated SELECT/WHERE references reuse these actual slots. Keep the single
            // statement inside the native protocol ceiling without truncating candidate groups.
            if ((long)locator.Count * tuples * 2 + range.Table.Properties.Length * 2L > ushort.MaxValue)
            {
                throw Unsupported("The complete point lookup exceeds the native parameter ceiling.");
            }

            var retained = 1L + tuples;
            frame.Execution.Retain(retained);

            try
            {
                return new PointBatch(range, frame, selected, groups, retained, tuples);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(
                    MySqlGraphMutationCleanup.Release(
                        frame.Boundary,
                        frame.Execution,
                        retained,
                        primary));

                throw;
            }

            void RequireTuple(
                IReadOnlyList<object?> values
            )
            {
                if (values.Count != locator.Count
                    || values.Any(value => value is null))
                {
                    throw Unsupported("A native point requires every actual nonnull primary-key coordinate.");
                }
            }
        }
    }
}
