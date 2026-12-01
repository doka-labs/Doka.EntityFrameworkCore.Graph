namespace Doka.Graph;

internal sealed partial class GraphExecutionObservations
{
    /// <summary>Observes active-owner capacity deltas; growth events and slots are not physical heap bytes.</summary>
    internal void ChangeCapacity(
        GraphObservationStorage storage,
        int oldCapacity,
        int newCapacity
    )
    {
        lock (Gate)
        {
            if (_closed)
            {
                return;
            }

            RecordOperation();

            if (!Identifier((int)storage, CapacityCount))
            {
                return;
            }

            if (oldCapacity < 0
                || newCapacity < 0)
            {
                _invalidity |= GraphObservationInvalidity.InvalidAmount;

                return;
            }

            var offset = (int)storage * 5;
            var difference = (long)newCapacity - oldCapacity;

            if (difference >= 0)
            {
                Add(ref _capacities[offset], difference);
                Add(ref _capacities[offset + 2], difference);

                if (difference != 0)
                {
                    Add(ref _capacities[offset + 4], 1);
                }
            }
            else
            {
                Subtract(ref _capacities[offset], -difference, GraphObservationInvalidity.CapacityUnderflow);
                Add(ref _capacities[offset + 3], -difference);
            }

            _capacities[offset + 1] = Math.Max(_capacities[offset + 1], _capacities[offset]);
        }
    }

    /// <summary>Observes signed encoding length without an encoding allocation or backing-array claim.</summary>
    internal void ObserveMagnitude(
        GraphObservationNumeric numeric,
        in BigInteger value
    )
    {
        lock (Gate)
        {
            if (_closed)
            {
                return;
            }

            RecordOperation();

            if (!Identifier((int)numeric, NumericCount))
            {
                return;
            }

            try
            {
                var bytes = value.GetByteCount(isUnsigned: false);
                var offset = (int)numeric * 2;
                Add(ref _magnitudes[offset], 1);
                _magnitudes[offset + 1] = Math.Max(_magnitudes[offset + 1], bytes);
            }
            catch (OverflowException)
            {
                _invalidity |= GraphObservationInvalidity.ArithmeticOverflow;
            }
        }
    }

    /// <summary>Reports active-owner slots, cumulative additions/withdrawals and positive capacity changes.</summary>
    internal readonly record struct CapacityObservation(
        GraphObservationStorage Storage,
        long Current,
        long Peak,
        long AddedSlots,
        long WithdrawnSlots,
        long Growths
    );

    /// <summary>Reports observations and maximum signed encoding bytes, never deduplicated backing bytes.</summary>
    internal readonly record struct MagnitudeObservation(
        GraphObservationNumeric Numeric,
        long Observations,
        long MaximumSignedBytes
    );
}
