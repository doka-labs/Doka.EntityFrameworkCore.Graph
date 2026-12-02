namespace Doka.Graph.Providers.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class ResultLookupGraph<TKey> : GraphAccess<long, TKey, long>
    where TKey : notnull;
