namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTypedPointReaderOwnershipTests
{
    private sealed class OwnedReader : ForwardingDbDataReader
    {
        private readonly ReaderFault _fault;
        private readonly string _schedule;

        public OwnedReader(
            DbDataReader inner,
            ReaderFault fault,
            string schedule
        )
            : base(inner)
        {
            _fault = fault;
            _schedule = schedule;
        }

        internal int CloseCount { get; private set; }
        internal int DisposeCount { get; private set; }
        internal int DataGetterCalls { get; private set; }

        public override long GetInt64(
            int ordinal
        )
        {
            DataGetterCalls++;

            return _schedule is "forged-value"
                ? 999L
                : Inner.GetInt64(ordinal);
        }

        public override int GetInt32(
            int ordinal
        )
        {
            DataGetterCalls++;

            return _schedule is "forged-ordinal"
                ? 99
                : Inner.GetInt32(ordinal);
        }

        public override object GetValue(
            int ordinal
        )
        {
            DataGetterCalls++;

            return _schedule is "forged-value"
                ? 999L
                : Inner.GetValue(ordinal);
        }

        public override T GetFieldValue<T>(
            int ordinal
        )
        {
            DataGetterCalls++;

            return Inner.GetFieldValue<T>(ordinal);
        }

        public override bool GetBoolean(
            int ordinal
        )
        {
            DataGetterCalls++;

            return _schedule is "forged-scalars"
                ? !Inner.GetBoolean(ordinal)
                : Inner.GetBoolean(ordinal);
        }

        public override byte GetByte(
            int ordinal
        )
        {
            DataGetterCalls++;

            return _schedule is "forged-scalars"
                ? byte.MaxValue
                : Inner.GetByte(ordinal);
        }

        public override short GetInt16(
            int ordinal
        )
        {
            DataGetterCalls++;

            return _schedule is "forged-scalars"
                ? short.MaxValue
                : Inner.GetInt16(ordinal);
        }

        public override decimal GetDecimal(
            int ordinal
        )
        {
            DataGetterCalls++;

            return _schedule is "forged-scalars"
                ? decimal.MinusOne
                : Inner.GetDecimal(ordinal);
        }

        public override double GetDouble(
            int ordinal
        )
        {
            DataGetterCalls++;

            return _schedule is "forged-scalars"
                ? double.NaN
                : Inner.GetDouble(ordinal);
        }

        public override float GetFloat(
            int ordinal
        )
        {
            DataGetterCalls++;

            return _schedule is "forged-scalars"
                ? float.NaN
                : Inner.GetFloat(ordinal);
        }

        public override string GetString(
            int ordinal
        )
        {
            DataGetterCalls++;

            return _schedule is "forged-scalars"
                ? "forged"
                : Inner.GetString(ordinal);
        }

        public override DateTime GetDateTime(
            int ordinal
        )
        {
            DataGetterCalls++;

            return _schedule is "forged-scalars"
                ? DateTime.MinValue
                : Inner.GetDateTime(ordinal);
        }

        protected override void CloseReader()
        {
            CloseCount++;
            Inner.Close();
            ThrowClose();
        }

        protected override async Task CloseReaderAsync()
        {
            CloseCount++;
            await Inner.CloseAsync();
            ThrowClose();
        }

        protected override void DisposeReader(
            bool disposing
        )
        {
            if (disposing)
            {
                DisposeCount++;
                Inner.Dispose();
                ThrowDispose();
            }
        }

        protected override async ValueTask DisposeReaderAsync()
        {
            DisposeCount++;
            await Inner.DisposeAsync();
            ThrowDispose();
        }

        private void ThrowClose()
        {
            if (_schedule is "close" or "body-close-dispose")
            {
                throw _fault.CloseFailure;
            }
        }

        private void ThrowDispose()
        {
            if (_schedule is "dispose" or "body-close-dispose")
            {
                throw _fault.DisposeFailure;
            }
        }
    }
}
