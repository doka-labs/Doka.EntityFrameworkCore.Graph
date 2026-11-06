namespace Doka.EntityFrameworkCore.Graph.Sqlite;

internal sealed partial class SqliteGraphWorkspaceDialect
{
    internal override bool SupportsCopiedResultBasis => true;

    // WHY: SQLite CTAS drops expression collations; numeric-only order avoids inventing text equality.
    internal override bool CopiedResultBasisNumericOrderOnly => true;

    internal override string CreateCopiedResultBasisSql(
        string quotedName,
        string emptySelect
    ) =>
        "CREATE TEMPORARY TABLE " + quotedName + " AS " + emptySelect;
}
