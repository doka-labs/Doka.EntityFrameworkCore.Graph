namespace Doka.Graph.Providers.Tests;

internal sealed class PairInstalledContext : PairContext
{
    public PairInstalledContext(
        DbContextOptions options,
        PairProbe probe
    )
        : base(options, probe) { }

    protected override bool Installed => true;
}
