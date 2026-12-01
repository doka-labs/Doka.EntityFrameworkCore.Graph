namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphCheckGrammar
{
    private static partial class CheckLexical
    {
        internal static string Quoted(
            string sql,
            ref int position,
            char delimiter,
            bool escapes,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            try
            {
                return MySqlGraphSqlStringLexical.Quoted(
                    sql,
                    ref position,
                    delimiter,
                    escapes,
                    execution,
                    cancellationToken);
            }
            catch (MySqlGraphSqlStringLexical.SyntaxException)
            {
                throw new CheckSyntaxException();
            }
        }

        /// <summary>Retains the CHECK grammar's rejection type while sharing native catalog decoding.</summary>
        internal static string CatalogQuoted(
            string sql,
            ref int position,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            try
            {
                return MySqlGraphSqlStringLexical.CatalogQuoted(sql, ref position, execution, cancellationToken);
            }
            catch (MySqlGraphSqlStringLexical.SyntaxException)
            {
                throw new CheckSyntaxException();
            }
        }

        internal static void Space(
            string sql,
            ref int position,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            while (position < sql.Length)
            {
                execution.Checkpoint(cancellationToken);

                if (WhiteSpace(sql[position]))
                {
                    position++;
                }
                else if (sql
                        .AsSpan(position)
                        .StartsWith("/*", StringComparison.Ordinal)
                    && !((position + 2 < sql.Length && sql[position + 2] is '!' or '+')
                        || (position + 3 < sql.Length && sql[position + 2] == 'M' && sql[position + 3] == '!')))
                {
                    Comment(sql, ref position, execution, cancellationToken);
                }
                else if (sql[position] == '#'
                    || (sql
                            .AsSpan(position)
                            .StartsWith("--", StringComparison.Ordinal)
                        && position + 2 < sql.Length
                        && WhiteSpace(sql[position + 2])))
                {
                    while (position < sql.Length
                        && sql[position] != '\n')
                    {
                        if ((position & 255) == 0)
                        {
                            execution.Checkpoint(cancellationToken);
                        }

                        position++;
                    }
                }
                else
                {
                    break;
                }
            }
        }

        private static void Comment(
            string sql,
            ref int position,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            position += 2;

            while (position + 1 < sql.Length)
            {
                if ((position & 255) == 0)
                {
                    execution.Checkpoint(cancellationToken);
                }

                if (sql[position] == '*'
                    && sql[position + 1] == '/')
                {
                    position += 2;

                    return;
                }

                if (sql[position] == '/'
                    && sql[position + 1] == '*')
                {
                    throw new CheckSyntaxException();
                }

                position++;
            }

            throw new CheckSyntaxException();
        }

        private static bool WhiteSpace(
            char value
        ) => value is >= '\t' and <= '\r' or ' ';

        private static bool WordCharacter(
            char value
        ) => char.IsAsciiLetterOrDigit(value) || value == '_' || value > 127;
    }
}
