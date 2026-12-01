namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphPhysicalSource
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    /// <summary>Retains one complete native seek tuple independently of previously returned scalar pages.</summary>
    internal sealed class Cursor : IDisposable
    {
        private readonly MySqlGraphNativeProtectionRead.Comparison[] _comparisons;
        private readonly IProperty[] _properties;
        private ProviderPosition? _after;
        private bool _disposed;
        private bool _ended;
        private bool _reading;

        private Cursor(
            Range range,
            MySqlGraphMutationScope frame,
            IReadOnlyList<IProperty> selected,
            IReadOnlyList<MySqlGraphNativeProtectionRead.Comparison>? comparisons
        )
        {
            Range = range;
            Frame = frame;
            _properties = Projection(range, selected);

            _comparisons = comparisons
                    ?.Select(comparison => comparison with
                    {
                        Value = MySqlGraphProjection.Snapshot(comparison.ExpectedProperty, comparison.Value),
                    })
                    .ToArray()
                ?? [];
        }

        internal Range Range { get; }

        internal MySqlGraphMutationScope Frame { get; }

        /// <summary>Clears the retained seek tuple without changing the Host transaction or native locks.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            if (_after is not null)
            {
                _after.Clear();
                _after = null;
            }

            Frame.Execution.Release(1);
        }

        /// <summary>Creates a cursor only after validating its privately acquired actual range.</summary>
        internal static Cursor Create(
            Range range,
            MySqlGraphMutationScope frame,
            IReadOnlyList<IProperty> selected,
            IReadOnlyList<MySqlGraphNativeProtectionRead.Comparison>? comparisons
        )
        {
            range.RequireCurrent(frame);
            frame.Execution.Retain(1);

            try
            {
                return new Cursor(range, frame, selected, comparisons);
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

        /// <summary>Returns a closed bounded native page, or null after an actually observed empty result.</summary>
        internal async ValueTask<Page?> ReadAsync(
            int maximum,
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum);
            Range.RequireCurrent(Frame);
            Frame.Validate(cancellationToken);

            if (_reading)
            {
                throw Invariant("A physical cursor cannot overlap its actual native page reads.");
            }

            if (_ended)
            {
                return null;
            }

            _reading = true;
            Page? page = null;
            Exception? failure = null;

            try
            {
                using var upper = await Page
                    .ReadMaximumAsync(Range, Frame, _after, cancellationToken)
                    .ConfigureAwait(false);

                if (upper is not null
                    && upper.CanAdvance)
                {
                    page = await Page
                        .ReadAsync(
                            Range,
                            Frame,
                            _properties,
                            _after,
                            maximum,
                            _comparisons,
                            upper,
                            cancellationToken)
                        .ConfigureAwait(false);
                }

                ObjectDisposedException.ThrowIf(_disposed, this);
                Range.RequireCurrent(Frame);
                Frame.Validate(cancellationToken);

                if (page is { Count: > 0 })
                {
                    if (_after is null)
                    {
                        _after = ProviderPosition.Capture(this, page, page.Count - 1);
                    }
                    else
                    {
                        _after.Replace(this, page, page.Count - 1);
                    }
                }
                else
                {
                    _ended = true;
                }
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            _reading = false;

            if (failure is not null)
            {
                _ended = true;
                failure = MySqlGraphPhysicalSource.Dispose(Frame, page, failure);
                failure = MySqlGraphPhysicalSource.Dispose(Frame, this, failure);
                GraphReadCleanup.Throw(failure);
            }

            return page;
        }

        internal void RequirePosition(
            Page page
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            Range.RequireCurrent(Frame);
            page.RequireOwner(Range, Frame);
        }
    }
}
