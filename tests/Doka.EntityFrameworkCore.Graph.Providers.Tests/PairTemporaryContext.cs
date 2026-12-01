namespace Doka.Graph.Providers.Tests;

internal sealed class PairTemporaryContext : PairContext
{
    public PairTemporaryContext(
        DbContextOptions options,
        PairProbe probe
    )
        : base(options, probe) { }

    protected override bool Installed => false;
}
