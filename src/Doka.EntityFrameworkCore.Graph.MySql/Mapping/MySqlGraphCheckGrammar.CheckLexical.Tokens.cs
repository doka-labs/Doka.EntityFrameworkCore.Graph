namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphCheckGrammar
{
    private static partial class CheckLexical
    {
        private static List<Token> Tokens(
            string sql,
            bool catalog,
            bool noBackslashEscapes,
            bool ansiQuotes,
            GraphExecutionScope execution,
            Action<long> retain,
            CancellationToken cancellationToken
        )
        {
            var lexing = new Lexing(sql, catalog, noBackslashEscapes, ansiQuotes, execution, cancellationToken);
            List<Token> result = [];
            var position = 0;

            while (position < sql.Length)
            {
                execution.Checkpoint(cancellationToken);
                execution.AcquireTransition();
                var before = position;
                Space(sql, ref position, execution, cancellationToken);

                if (position == sql.Length)
                {
                    break;
                }

                var value = sql[position];
                retain(2);
                var quoted = value is '\'' or '`' or '"';
                var boundary = TokenBoundary(result, value, quoted, position == before);

                if (quoted)
                {
                    result.Add(QuotedToken(lexing, result, ref position, value, boundary));
                }
                else if (sql
                    .AsSpan(position)
                    .StartsWith("/*", StringComparison.Ordinal))
                {
                    throw new CheckSyntaxException();
                }
                else if (WordCharacter(value))
                {
                    result.Add(WordToken(lexing, ref position));
                }
                else
                {
                    result.Add(OperatorToken(sql, ref position, boundary));
                }
            }

            if (result.Count == 0)
            {
                throw new CheckSyntaxException();
            }

            return result;
        }

        private static byte TokenBoundary(
            List<Token> result,
            char value,
            bool quoted,
            bool adjacent
        ) => true switch
        {
            _ when result.Count > 0
                && result[^1].Kind == 'w'
                && (quoted || (value == '(' && Keyword(result[^1].Text) is null)) => adjacent
                    ? (byte)1
                    : (byte)2,
            _ => 0,
        };

        private static Token QuotedToken(
            Lexing lexing,
            List<Token> result,
            ref int position,
            char value,
            byte boundary
        )
        {
            var identifier = value == '`' || (value == '"' && lexing.AnsiQuotes);

            if (!identifier
                && lexing.Catalog
                && result.Count > 0
                && result[^1] is { Kind: 'w', Text: var prior }
                && prior.StartsWith('_'))
            {
                throw new CheckSyntaxException();
            }

            return new Token(
                identifier
                    ? 'i'
                    : 's',
                Quoted(
                    lexing.Sql,
                    ref position,
                    value,
                    !identifier && (lexing.Catalog || !lexing.NoBackslashEscapes),
                    lexing.Execution,
                    lexing.CancellationToken),
                boundary);
        }

        private static Token WordToken(
            Lexing lexing,
            ref int position
        )
        {
            var sql = lexing.Sql;
            var first = position;
            var number = char.IsAsciiDigit(sql[position]);

            while (position < sql.Length
                && (WordCharacter(sql[position])
                    || (number && sql[position] == '.')))
            {
                if ((position & 255) == 0)
                {
                    lexing.Execution.Checkpoint(lexing.CancellationToken);
                }

                position++;
            }

            var word = sql[first..position];

            if (lexing.Catalog
                && word.Equals("_utf8mb4", StringComparison.OrdinalIgnoreCase)
                && sql
                    .AsSpan(position)
                    .StartsWith("\\'", StringComparison.Ordinal))
            {
                return new Token('s', CatalogQuoted(sql, ref position, lexing.Execution, lexing.CancellationToken), 0);
            }

            if (word is ['x' or 'X' or 'b' or 'B' or 'n' or 'N']
                && position < sql.Length
                && sql[position] == '\'')
            {
                return PrefixedToken(lexing, ref position, char.ToLowerInvariant(word[0]));
            }

            return new Token(
                number
                    ? 'v'
                    : 'w',
                word,
                0);
        }

        private static Token PrefixedToken(
            Lexing lexing,
            ref int position,
            char prefix
        )
        {
            var text = Quoted(
                lexing.Sql,
                ref position,
                '\'',
                prefix == 'n'
                && (lexing.Catalog || !lexing.NoBackslashEscapes),
                lexing.Execution,
                lexing.CancellationToken);

            if ((prefix == 'x' && text.Any(character => !char.IsAsciiHexDigit(character)))
                || (prefix == 'b' && text.Any(character => character is not ('0' or '1'))))
            {
                throw new CheckSyntaxException();
            }

            return new Token(
                prefix,
                prefix == 'x'
                    ? text.ToUpperInvariant()
                    : text,
                0);
        }

        private static Token OperatorToken(
            string sql,
            ref int position,
            byte boundary
        )
        {
            var first = position;

            if (sql[position] == '$')
            {
                throw new CheckSyntaxException();
            }

            position++;

            foreach (var operation in s_operators)
            {
                if (sql
                    .AsSpan(first)
                    .StartsWith(operation, StringComparison.Ordinal))
                {
                    position = first + operation.Length;
                    break;
                }
            }

            return new Token('p', sql[first..position], boundary);
        }

        /// <summary>Holds the input text and the quoting modes one tokenization pass applies.</summary>
        private readonly record struct Lexing(
            string Sql,
            bool Catalog,
            bool NoBackslashEscapes,
            bool AnsiQuotes,
            GraphExecutionScope Execution,
            CancellationToken CancellationToken
        );
    }
}
