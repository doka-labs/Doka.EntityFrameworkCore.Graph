namespace Doka.Graph.Tests;

/// <summary>Declares the literal rational duration (Intercept + Slope * departure) / Denominator.</summary>
internal readonly record struct JourneyOracleSection(
    JourneyOracleWindow Domain,
    BigInteger Intercept,
    BigInteger Slope,
    long Denominator
);
