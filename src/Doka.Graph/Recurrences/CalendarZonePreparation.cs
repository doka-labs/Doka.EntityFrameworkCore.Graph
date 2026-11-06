namespace Doka.Graph;

/// <summary>Owns the narrowly activated framework raw-metadata capture boundary.</summary>
internal static class CalendarZonePreparation
{
    /// <summary>Captures a named zone once for reuse by an explicit metadata or operation owner.</summary>
    [RequiresDynamicCode("Calendar zone capture uses the closed framework DataContractSerializer route.")]
    [RequiresUnreferencedCode("Calendar zone capture requires the framework's raw serialization metadata.")]
    internal static CalendarZoneSnapshot Capture(
        string zoneId
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(zoneId);

        return Capture(TimeZoneInfo.FindSystemTimeZoneById(zoneId));
    }

    /// <summary>Captures exact raw descriptors without deserializing or retaining serialized XML.</summary>
    [RequiresDynamicCode("Calendar zone capture uses the closed framework DataContractSerializer route.")]
    [RequiresUnreferencedCode("Calendar zone capture requires the framework's raw serialization metadata.")]
    internal static CalendarZoneSnapshot Capture(
        TimeZoneInfo zone
    )
    {
        ArgumentNullException.ThrowIfNull(zone);

        return Net10CalendarZoneMetadata.Capture(zone, null);
    }

    /// <summary>Captures a named zone under one operation's budgets and explicit metadata lifetime.</summary>
    [RequiresDynamicCode("Calendar zone capture uses the closed framework DataContractSerializer route.")]
    [RequiresUnreferencedCode("Calendar zone capture requires the framework's raw serialization metadata.")]
    internal static CalendarZoneCapture Capture(
        string zoneId,
        GraphExecutionScope execution
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(zoneId);
        ArgumentNullException.ThrowIfNull(execution);
        execution.Checkpoint();

        return Capture(TimeZoneInfo.FindSystemTimeZoneById(zoneId), execution);
    }

    /// <summary>Reserves all owned raw and prepared metadata before the corresponding copies are made.</summary>
    [RequiresDynamicCode("Calendar zone capture uses the closed framework DataContractSerializer route.")]
    [RequiresUnreferencedCode("Calendar zone capture requires the framework's raw serialization metadata.")]
    internal static CalendarZoneCapture Capture(
        TimeZoneInfo zone,
        GraphExecutionScope execution
    )
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(execution);
        var capture = new CalendarZoneCapture(execution);

        try
        {
            capture.Publish(Net10CalendarZoneMetadata.Capture(zone, capture));

            return capture;
        }
        catch (Exception failure)
        {
            GraphReadCleanup.Throw(capture.Release(failure));

            throw;
        }
    }
}
