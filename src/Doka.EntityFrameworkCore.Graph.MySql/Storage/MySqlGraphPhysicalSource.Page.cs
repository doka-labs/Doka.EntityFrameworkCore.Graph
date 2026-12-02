namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Reads and owns bounded native scalar pages independently of logical graph participation.</summary>
internal static partial class MySqlGraphPhysicalSource
{
    // WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core
    // and ADO.NET accept them only as object.
    /// <summary>Owns physical scalar rows with no compatibility with logical current-source pages.</summary>
    internal sealed partial class Page : IDisposable
    {
        private static readonly object s_nativeNull = new();
        private readonly int _comparisonCount;
        private readonly int _groupCount;
        private readonly bool _maximumRead;
        private readonly IProperty[] _properties;
        private readonly IProperty[] _providerProperties;
        private readonly List<Row> _rows = [];
        private bool _canAdvance;
        private bool _disposed;

        private Page(
            Range range,
            MySqlGraphMutationScope frame,
            IProperty[] properties,
            int comparisonCount,
            int groupCount = 0,
            bool maximumRead = false
        )
        {
            Range = range;
            Frame = frame;
            _properties = properties;
            _comparisonCount = comparisonCount;
            _groupCount = groupCount;
            _maximumRead = maximumRead;
            _providerProperties = ProviderColumns(range.Table, properties)

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();
        }

        /// <summary>Gets the number of retained actual physical rows.</summary>
        internal int Count => _rows.Count;

        /// <summary>Reports the native upper row's comparison with the caller's previous position.</summary>
        internal bool CanAdvance
        {
            get
            {
                RequireMaximum(Frame, Range.Table);

                return _canAdvance;
            }
        }

        internal Range Range { get; }

        internal MySqlGraphMutationScope Frame { get; }

        /// <summary>Clears every owned row and releases its actual reservations even after cancellation.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            var count = _rows.Count;

            for (var index = 0; index < count; index++)
            {
                Array.Clear(_rows[index].Values);
                Array.Clear(_rows[index].ProviderValues);
            }

            _rows.Clear();
            Frame.Execution.Release(count + 1L);
        }

        private void RequireCurrent()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            Range.RequireCurrent(Frame);
        }

        private readonly record struct Row(
            object?[] Values,
            object?[] ProviderValues,
            Type[] ProviderTypes,
            ulong Matches
        );
    }
}
