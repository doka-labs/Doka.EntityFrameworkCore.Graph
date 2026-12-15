namespace Doka.Graph.Providers.Tests;

internal readonly record struct LookupCompositeKey(
    long Part,
    Guid GuidPart
);
