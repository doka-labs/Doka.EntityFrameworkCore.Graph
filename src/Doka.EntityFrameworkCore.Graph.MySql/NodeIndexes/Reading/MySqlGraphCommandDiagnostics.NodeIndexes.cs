namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphCommandDiagnostics
{
    /// <inheritdoc />
    protected override MySqlGraphSessionLease? NodeIndexReadPreparationLease => _lease.HasNodeIndexReadScope
        ? _lease
        : null;
}
