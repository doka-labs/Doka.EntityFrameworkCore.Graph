namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphCheckGrammar
{
    /// <summary>Shares SQL quote and trivia rules without interpreting arbitrary Host expressions.</summary>
    private static partial class CheckLexical
    {
        private static readonly string[] s_operators =
            ["<=>", "->>", "<=", ">=", "<>", "!=", "<<", ">>", "||", "&&", ":=", "->"];

        private static readonly string[] s_keywords =
        [
            "AND", "OR", "XOR", "IS", "NOT", "NULL", "TRUE", "FALSE", "BETWEEN", "IN", "LIKE", "REGEXP", "RLIKE",
            "DIV", "MOD", "CASE", "WHEN", "THEN", "ELSE", "END", "ESCAPE", "COLLATE", "AS", "USING", "INTERVAL",
            "BINARY",
        ];

        private static (int Start, int End) WholeExpression(
            IReadOnlyList<Token> tokens,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            var leading = 0;

            while (leading < tokens.Count
                && tokens[leading] is { Kind: 'p', Text: "(" })
            {
                leading++;
            }

            var removable = leading;
            var depth = 0;

            for (var index = 0; index < tokens.Count; index++)
            {
                execution.Checkpoint(cancellationToken);
                execution.AcquireTransition();

                if (tokens[index] is { Kind: 'p', Text: "(" })
                {
                    depth++;
                }
                else if (tokens[index] is { Kind: 'p', Text: ")" })
                {
                    if (--depth < 0)
                    {
                        throw new CheckSyntaxException();
                    }

                    if (depth < removable
                        && index != tokens.Count - 1 - depth)
                    {
                        removable = depth;
                    }
                }
            }

            if (depth != 0
                || removable * 2L >= tokens.Count)
            {
                throw new CheckSyntaxException();
            }

            return (removable, tokens.Count - 1 - removable);
        }

        private static string CanonicalText(
            IReadOnlyList<Token> tokens,
            int index,
            IReadOnlyDictionary<string, IProperty> columns
        )
        {
            var token = tokens[index];

            if ((index > 0 && tokens[index - 1] is { Kind: 'p', Text: "." })
                || (index + 1 < tokens.Count && tokens[index + 1] is { Kind: 'p', Text: "." })
                || (token.Kind == 'i'
                    && index + 1 < tokens.Count
                    && tokens[index + 1] is { Kind: 'p', Text: "(" }))
            {
                return token.Text;
            }

            if (token.Kind == 'i')
            {
                foreach (var name in columns.Keys)
                {
                    if (AsciiEquals(name, token.Text))
                    {
                        return name;
                    }
                }
            }
            else if (token.Kind == 'w')
            {
                return Keyword(token.Text) ?? token.Text;
            }

            return token.Text;
        }

        private static Token Comparable(
            IReadOnlyList<Token> tokens,
            int index,
            IReadOnlyDictionary<string, IProperty> columns
        )
        {
            var token = tokens[index];

            if (token.Kind != 's'
                || index < 2
                || tokens[index - 1] is not { Kind: 'p', Text: "=" }
                || tokens[index - 2].Kind is not ('i' or 'w')
                || !long.TryParse(
                    token.Text,
                    NumberStyles.AllowLeadingSign,
                    CultureInfo.InvariantCulture,
                    out var number)
                || token.Text != number.ToString(CultureInfo.InvariantCulture))
            {
                return token;
            }

            var name = tokens[index - 2].Text;

            // WHY: Keep the ASCII column match and native integer-type check together before canonicalizing a CHECK
            // token.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var pair in columns)
            {
                if (AsciiEquals(pair.Key, name)
                    && pair
                            .Value
                            .GetRelationalTypeMapping()
                            .StoreTypeNameBase
                            .ToLowerInvariant()
                        is "tinyint" or "smallint" or "mediumint" or "int" or "integer" or "bigint")
                {
                    // WHY: MySQL retains an originally quoted canonical integer in its CHECK printer.
                    // Its actual validated integer column compares that value numerically. Text columns
                    // keep their distinct token kinds, including the negative string-versus-number cases.
                    return token with { Kind = 'v' };
                }
            }

            return token;
        }

        private static string? Keyword(
            string value
        )
        {
            // WHY: Return the first ASCII keyword match from the closed grammar vocabulary.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var keyword in s_keywords)
            {
                if (AsciiEquals(keyword, value))
                {
                    return keyword;
                }
            }

            return null;
        }

        private static bool AsciiEquals(
            string first,
            string second
        )
        {
            if (first.Length != second.Length)
            {
                return false;
            }

            for (var index = 0; index < first.Length; index++)
            {
                var a = first[index];
                var b = second[index];

                if ((a is >= 'A' and <= 'Z'
                        ? (char)(a + ('a' - 'A'))
                        : a)
                    != (b is >= 'A' and <= 'Z'
                        ? (char)(b + ('a' - 'A'))
                        : b))
                {
                    return false;
                }
            }

            return true;
        }

        private readonly record struct Token(
            char Kind,
            string Text,
            byte Boundary
        );
    }
}
