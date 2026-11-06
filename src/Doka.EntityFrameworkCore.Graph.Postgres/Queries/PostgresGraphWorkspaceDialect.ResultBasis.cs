namespace Doka.EntityFrameworkCore.Graph.Postgres;

internal sealed partial class PostgresGraphWorkspaceDialect
{
    internal override bool SupportsCopiedResultBasis => true;

    internal override string CreateCopiedResultBasisSql(
        string quotedName,
        string emptySelect
    ) =>
        "CREATE TEMPORARY TABLE " + quotedName + " ON COMMIT PRESERVE ROWS AS " + emptySelect;
}
