namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Constructs deterministic faults with the pinned driver's actual error and transience semantics.</summary>
internal static class NativeCompletionFault
{
    internal static Exception Create(
        bool nativeTimeout,
        string message
    )
    {
        if (!nativeTimeout)
        {
            return new InvalidOperationException(message);
        }

        // WHY: The pinned driver has no public constructor; preserve its real timeout classification in this probe.
        var constructor = typeof(MySqlException).GetConstructor(
                BindingFlags.Instance | BindingFlags.NonPublic,
                [typeof(MySqlErrorCode), typeof(string)])
            ?? throw new InvalidOperationException("The pinned MySqlConnector fault constructor is unavailable.");

        return (MySqlException)constructor.Invoke([MySqlErrorCode.CommandTimeoutExpired, message]);
    }
}
