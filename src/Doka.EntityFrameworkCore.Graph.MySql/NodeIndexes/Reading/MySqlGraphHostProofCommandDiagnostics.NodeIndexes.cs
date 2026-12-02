namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphHostProofCommandDiagnostics
{
    /// <inheritdoc />
    protected override MySqlGraphSessionLease? NodeIndexReadPreparationLease => MySqlGraphSessionLease
        .HasAnyNodeIndexReadScope
        ? MySqlGraphSessionLease.NodeIndexReadLease(
            _services.GetRequiredService<ICurrentDbContext>()
                .Context)
        : null;
}
