namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphCommandDiagnostics
{
    /// <inheritdoc />
    protected override MySqlGraphSessionLease? NodeIndexReadPreparationLease => _lease.HasNodeIndexReadScope
        ? _lease
        : null;
}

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
