namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphPhysicalSource
{
    /// <summary>Replays a captured range predicate input without claiming an observed source row.</summary>
    internal sealed class PrefixPointInput
    {
        private readonly MySqlGraphMutationScope _frame;
        private readonly MySqlGraphNativeProtectionRead.Prefix _prefix;
        private readonly IProperty _property;
        private readonly Range _range;

        private PrefixPointInput(
            Range range,
            MySqlGraphMutationScope frame,
            MySqlGraphNativeProtectionRead.Prefix prefix,
            IProperty property
        )
        {
            _range = range;
            _frame = frame;
            _prefix = prefix;
            _property = property;
        }

        internal static PrefixPointInput Create(
            Range range,
            MySqlGraphMutationScope frame,
            IProperty property
        )
        {
            range.RequireCurrent(frame);

            if (!range.Table.Metadata.FindPrimaryKey()!.Properties.Contains(property))
            {
                throw Unsupported("A prefix point input requires an actual complete-PK property.");
            }

            var prefix = range.RequirePrefix(frame, range.Table.Metadata);
            _ = prefix.PointParameter(frame, range.Table, property, "prefixPoint");

            return new PrefixPointInput(range, frame, prefix, property);
        }

        internal PrefixPointInput Snapshot(
            Range range,
            MySqlGraphMutationScope frame,
            IProperty property
        )
        {
            _range.RequireCurrent(_frame);

            if (!ReferenceEquals(_range, range)
                || !ReferenceEquals(_frame, frame)
                || !ReferenceEquals(_property, property))
            {
                throw Unsupported("A prefix point input requires its original actual range, frame and property.");
            }

            return this;
        }

        internal MySqlGraphParameter Parameter(
            IProperty property,
            string name
        )
        {
            Snapshot(_range, _frame, property);

            return _prefix.PointParameter(_frame, _range.Table, _property, name);
        }
    }
}
