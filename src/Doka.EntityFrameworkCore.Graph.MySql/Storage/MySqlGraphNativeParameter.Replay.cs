namespace Doka.EntityFrameworkCore.Graph.MySql;

internal readonly partial struct MySqlGraphNativeParameter
{
    /// <summary>Recreates only a recognized sealed input recipe under the requested command parameter name.</summary>
    internal static MySqlParameter? ReplayParameter(
        object? value,
        string name
    ) => value switch
    {
        ReplayValue replay => replay.CreateParameter(name),
        PointReplayValue point => point.CreateParameter(name),
        InputReplayValue input => input.CreateParameter(name),
        _ => null,
    };

    /// <summary>Copies a completed prefix's nonnull bound input without Host snapshot or encoding.</summary>
    internal static object PointReplay(
        object? value,
        RelationalTypeMapping mapping
    ) => value is ReplayValue replay
        ? replay.Point(mapping)
        : throw new GraphQueryException(
            GraphQueryFailureReason.UnsupportedCombination,
            "The point prefix requires an actual captured nonnull bound native input.");

    /// <summary>Detaches only an actual sealed replay input without invoking its Host model comparer.</summary>
    internal static bool TrySnapshotReplay(
        object? value,
        RelationalTypeMapping mapping,
        out object? snapshot
    )
    {
        if (value is ReplayValue replay)
        {
            snapshot = replay.Snapshot(mapping);

            return true;
        }

        snapshot = null;

        return false;
    }

    private sealed class ReplayValue
    {
        private readonly RelationalTypeMapping _mapping;
        private readonly MySqlGraphNativeParameter _parameter;

        public ReplayValue(
            MySqlGraphNativeParameter parameter,
            RelationalTypeMapping mapping
        )
        {
            _parameter = parameter;
            _mapping = mapping;
        }

        internal MySqlParameter CreateParameter(
            string name
        ) => _parameter.CreateParameter(_mapping, name);

        internal ReplayValue Snapshot(

            // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
            RelationalTypeMapping expected
        )
        {
            if (!ReferenceEquals(_mapping, expected))
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    "The native replay input belongs to another actual mapped parameter.");
            }

            return new ReplayValue(new MySqlGraphNativeParameter(_parameter, _mapping), _mapping);
        }

        internal PointReplayValue Point(

            // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
            RelationalTypeMapping expected
        )
        {
            if (!ReferenceEquals(_mapping, expected))
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    "The point prefix belongs to another actual mapped native input.");
            }

            return _parameter.Point();
        }
    }

    private sealed class InputReplayValue
    {
        private readonly MySqlGraphNativeParameter _parameter;

        public InputReplayValue(
            MySqlGraphNativeParameter parameter
        )
        {
            _parameter = parameter;
        }

        internal MySqlParameter CreateParameter(
            string name
        ) => _parameter.CreateNativeParameter(name);
    }

    private sealed class PointReplayValue
    {
        private readonly MySqlGraphNativeParameter _parameter;

        public PointReplayValue(
            MySqlGraphNativeParameter parameter
        )
        {
            _parameter = parameter;
        }

        internal MySqlParameter CreateParameter(
            string name
        ) => _parameter.CreateNativeParameter(name);
    }
}
