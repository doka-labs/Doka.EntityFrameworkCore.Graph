namespace Doka.Graph.Providers.Tests;

internal sealed class InstalledResultLookupContext<TKey> : ResultLookupContext<TKey>
    where TKey : notnull
{
    public InstalledResultLookupContext(
        DbContextOptions<InstalledResultLookupContext<TKey>> options,
        ResultLookupProbe probe
    )
        : base(options, probe) { }

    protected override bool Installed => true;
}
