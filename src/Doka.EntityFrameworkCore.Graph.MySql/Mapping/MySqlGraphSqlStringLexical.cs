namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Shares native string and escaped catalog-string grammar for CHECK and default qualification.</summary>
internal static class MySqlGraphSqlStringLexical
{
    /// <summary>Reads one complete quoted scalar; trailing expressions and unknown introducers are rejected.</summary>
    internal static bool TryReadCatalogLiteral(
        string sql,
        GraphExecutionScope execution,
        CancellationToken cancellationToken,
        out string? value
    )
    {
        var position = 0;

        try
        {
            if (sql.StartsWith("_utf8mb4", StringComparison.OrdinalIgnoreCase))
            {
                position = "_utf8mb4".Length;
                value = CatalogQuoted(sql, ref position, execution, cancellationToken);
            }
            else
            {
                value = Quoted(sql, ref position, '\'', true, execution, cancellationToken);
            }

            if (position == sql.Length)
            {
                return true;
            }
        }
        catch (SyntaxException)
        {
            // WHY: Unknown native syntax is an unqualified literal, never an executable expression.
        }

        value = null;

        return false;
    }

    /// <summary>Decodes one quoted SQL token using the caller's already qualified escape mode.</summary>
    internal static string Quoted(
        string sql,
        ref int position,
        char delimiter,
        bool escapes,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        if (position == sql.Length
            || sql[position++] != delimiter)
        {
            throw new SyntaxException();
        }

        var text = new StringBuilder();

        while (position < sql.Length)
        {
            if ((position & 255) == 0)
            {
                execution.Checkpoint(cancellationToken);
            }

            var value = sql[position++];

            if (value == delimiter)
            {
                if (position < sql.Length
                    && sql[position] == delimiter)
                {
                    position++;
                    text.Append(delimiter);
                    continue;
                }

                return text.ToString();
            }

            if (escapes && value == '\\')
            {
                if (position == sql.Length)
                {
                    throw new SyntaxException();
                }

                value = sql[position++];

                AppendEscaped(text, value);

                continue;
            }

            text.Append(value);
        }

        throw new SyntaxException();
    }

    /// <summary>Decodes only MySQL's observed escaped-delimiter UTF8 catalog production.</summary>
    internal static string CatalogQuoted(
        string sql,
        ref int position,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        if (!sql
            .AsSpan(position)
            .StartsWith("\\'", StringComparison.Ordinal))
        {
            throw new SyntaxException();
        }

        position += 2;
        var text = new StringBuilder();

        while (position < sql.Length)
        {
            execution.Checkpoint(cancellationToken);
            var value = CatalogCharacter(sql, ref position);

            if (value == '\'')
            {
                var after = position;

                if (after < sql.Length
                    && CatalogCharacter(sql, ref after) == '\'')
                {
                    position = after;
                    text.Append('\'');

                    continue;
                }

                return text.ToString();
            }

            if (value == '\\')
            {
                // WHY: Native catalogs escape both quote delimiters and the SQL printer's
                // existing backslashes. Decode that catalog layer here, then the ordinary SQL
                // string escape once. Expected SQL never enters this native-only production.
                AppendEscaped(text, CatalogCharacter(sql, ref position));

                continue;
            }

            text.Append(value);
        }

        throw new SyntaxException();
    }

    private static char CatalogCharacter(
        string sql,
        ref int position
    )
    {
        if (position == sql.Length)
        {
            throw new SyntaxException();
        }

        var value = sql[position++];

        if (value == '\'')
        {
            throw new SyntaxException();
        }

        if (value != '\\')
        {
            return value;
        }

        if (position == sql.Length
            || sql[position] is not ('\\' or '\''))
        {
            throw new SyntaxException();
        }

        return sql[position++];
    }

    private static void AppendEscaped(
        StringBuilder text,
        char value
    )
    {
        if (value is '_' or '%')
        {
            text.Append('\\');
        }

        text.Append(DecodeEscape(value));
    }

    /// <summary>Decodes one native backslash escape without imposing the caller's grammar or SQL mode.</summary>
    internal static char DecodeEscape(
        char value
    ) => value switch
    {
        '0' => '\0',
        'b' => '\b',
        't' => '\t',
        'n' => '\n',
        'r' => '\r',
        'Z' => (char)26,
        _ => value,
    };

    /// <summary>Identifies lexical rejection without converting cancellation or budget failures into syntax.</summary>
    internal sealed class SyntaxException : Exception { }
}
