namespace Doka.Graph;

/// <summary>Identifies the input representations compared by V12.</summary>
internal enum GraphInputCaptureStrategy
{
    /// <summary>Uses bounded direct capture and spills larger or projected inputs to native storage.</summary>
    AdaptiveDirect,

    /// <summary>Retains the native-staging reference even when a complete input would fit the direct buffer.</summary>
    DatabaseStaging,
}
