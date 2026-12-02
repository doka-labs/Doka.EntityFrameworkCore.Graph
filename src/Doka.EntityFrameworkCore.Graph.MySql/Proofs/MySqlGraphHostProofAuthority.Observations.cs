namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphHostProofAuthority
{
    /// <summary>Delimits one existing Graph-owned marker invocation without another heap owner.</summary>
    internal readonly struct MarkerObservation : IDisposable
    {
        private readonly MySqlGraphHostProofAuthority? _owner;
        private readonly FrameRegistration? _frame;
        private readonly long _version;

        internal MarkerObservation(
            MySqlGraphHostProofAuthority owner,
            FrameRegistration frame,
            long version
        )
        {
            _owner = owner;
            _frame = frame;
            _version = version;
        }

        /// <summary>Ends only the still-current frame's marker observation.</summary>
        public void Dispose()
        {
            if (_owner is null
                || _frame is null)
            {
                return;
            }

            lock (_owner._gate)
            {
                if (ReferenceEquals(_owner._frame, _frame)
                    && _frame.MarkerVersion == _version)
                {
                    _frame.MarkerDepth = 0;
                }
            }
        }
    }

    /// <summary>Delimits one actual Graph dispatch; a stale copied observation cannot end a later command.</summary>
    internal readonly struct DispatchObservation : IDisposable
    {
        private readonly MySqlGraphHostProofAuthority? _owner;
        private readonly FrameRegistration? _frame;
        private readonly long _version;

        internal DispatchObservation(
            MySqlGraphHostProofAuthority owner,
            FrameRegistration frame,
            long version
        )
        {
            _owner = owner;
            _frame = frame;
            _version = version;
        }

        /// <summary>Ends only the still-current frame's exact observed Graph dispatch.</summary>
        public void Dispose()
        {
            if (_owner is null
                || _frame is null)
            {
                return;
            }

            lock (_owner._gate)
            {
                if (ReferenceEquals(_owner._frame, _frame)
                    && _frame.GraphDispatchVersion == _version)
                {
                    _frame.GraphDispatchDepth = 0;
                    _frame.GraphCommand = null;
                    _frame.GraphCommandId = Guid.Empty;
                }
            }
        }
    }
}
