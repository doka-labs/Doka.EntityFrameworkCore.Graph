namespace Doka.Graph;

/// <summary>Isolates the .NET 10 raw time-zone contract and the exact rule-selection comparison model.</summary>
/// <remarks>
/// Public adjustment-rule export rewrites Unix raw activation boundaries. This adapter retains the
/// closed serialized fields and rejects unknown shapes; calendar consumers depend only on snapshots.
/// See
/// https://github.com/dotnet/runtime/blob/v10.0.14/src/libraries/System.Private.CoreLib/src/System/TimeZoneInfo.Unix.cs
/// and https://github.com/dotnet/runtime/blob/v10.0.14/src/libraries/System.Private.CoreLib/src/System/TimeZoneInfo.cs.
/// </remarks>
internal static partial class Net10CalendarZoneMetadata
{
    /// <summary>Captures the closed raw schema and freezes its clock authority within one owned lifetime.</summary>
    [RequiresDynamicCode("Calendar zone capture uses the closed framework DataContractSerializer route.")]
    [RequiresUnreferencedCode("Calendar zone capture requires the framework's raw serialization metadata.")]
    internal static CalendarZoneSnapshot Capture(
        TimeZoneInfo zone,
        CalendarZoneCapture? capture
    )
    {
        // WHY: GetAdjustmentRules reconstructs public descriptors and can erase raw UTC activation ticks.
        Type[] knownTypes =
        [
            typeof(TimeZoneInfo.AdjustmentRule[]),
            typeof(TimeZoneInfo.AdjustmentRule),
            typeof(TimeZoneInfo.TransitionTime),
            typeof(DayOfWeek),
        ];

        var serializer = new DataContractSerializer(typeof(TimeZoneInfo), knownTypes);
        var rules = new OwnedRawRules(capture);
        SnapshotWriter? writer = null;
        CalendarZoneSnapshot? snapshot = null;
        Exception? primary = null;

        try
        {
            serializer.SetSerializationSurrogateProvider(rules);
            writer = new SnapshotWriter(zone, capture);
            serializer.WriteObject(writer, zone);
            var frozenZone = rules.Freeze(zone);
            rules.Dispose();
            snapshot = writer.Complete(frozenZone);
        }
        catch (Exception failure)
        {
            primary = failure;
        }

        // WHY: Counter cleanup can fail independently; reverse-order disposal must retain the serializer's primary.
        primary = GraphReadCleanup.Capture(writer, primary);
        primary = GraphReadCleanup.Capture(rules, primary);
        GraphReadCleanup.Throw(primary);

        return snapshot ?? throw new InvalidOperationException("The calendar zone capture did not complete.");
    }

    /// <summary>
    /// Separates the borrowed framework rule container from the completed snapshot's native authority.
    /// </summary>
    private sealed class OwnedRawRules : ISerializationSurrogateProvider, IDisposable
    {
        private readonly CalendarZoneCapture? _capture;
        private int _retainedRules;
        private TimeZoneInfo.AdjustmentRule[]? _rules;

        internal OwnedRawRules(
            CalendarZoneCapture? capture
        )
        {
            _capture = capture;
        }

        /// <summary>Releases the capture-local reference after publication or failure.</summary>
        public void Dispose()
        {
            _rules = null;
            var retained = _retainedRules;
            _retainedRules = 0;
            _capture?.ReleaseRecords(retained);
        }

        /// <inheritdoc />
        public Type GetSurrogateType(
            Type type
        ) => type;

        // WHY: ISerializationSurrogateProvider declares object in this signature.
        /// <inheritdoc />
        public object GetObjectToSerialize(
            object obj,
            Type targetType
        )
        {
            if (obj is TimeZoneInfo.AdjustmentRule[] rules)
            {
                // WHY: Disabled-DST custom zones retain the caller's mutable array. The callback sees
                // that actual raw container before its elements; targetType can still be System.Object.
                // AdjustmentRule is sealed and immutable, so copying only its container preserves raw data.
                if (_rules is null)
                {
                    _capture?.Retain(rules.Length);
                    _retainedRules = rules.Length;
                    _rules = (TimeZoneInfo.AdjustmentRule[])rules.Clone();
                }

                return _rules;
            }

            return obj;
        }

        // WHY: ISerializationSurrogateProvider declares object in this signature.
        /// <inheritdoc />
        public object GetDeserializedObject(
            object obj,
            Type targetType
        ) => throw new NotSupportedException("Calendar zone capture never deserializes objects.");

        /// <summary>Builds the native clock authority from the same owned raw rules the writer consumed.</summary>
        internal TimeZoneInfo Freeze(
            TimeZoneInfo original
        )
        {
            // WHY: Null raw rules have no surrogate callback. Both native factory branches receive only
            // private rules; preserving the original flag also retains disabled-DST custom-zone behavior.
            var clonesRules = original.SupportsDaylightSavingTime && _rules is { Length: > 0 };

            // WHY: The enabled-DST factory clones the private container again; the disabled branch transfers it.
            if (clonesRules)
            {
                _capture?.Retain(_retainedRules);
            }

            _capture?.Checkpoint();
            var frozen = TimeZoneInfo.CreateCustomTimeZone(
                original.Id,
                original.BaseUtcOffset,
                original.DisplayName,
                original.StandardName,
                original.DaylightName,
                _rules,
                disableDaylightSavingTime: !original.SupportsDaylightSavingTime);

            if (!clonesRules)
            {
                _retainedRules = 0;
            }

            return frozen;
        }
    }
}
