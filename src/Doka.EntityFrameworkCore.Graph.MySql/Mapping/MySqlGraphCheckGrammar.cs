namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Compares declared CHECK expressions and recognizes generated predicate rewrites.</summary>
/// <remarks>Physical table inspection consumes this closed grammar without owning SQL syntax state.</remarks>
internal static class MySqlGraphCheckGrammar
{
    /// <summary>Owns one declared CHECK inventory and consumes each native predicate at most once.</summary>
    /// <remarks>Prepared syntax is confined to the current native metadata observation and its SQL modes.</remarks>
    internal sealed class Inventory : IDisposable
    {
        private readonly bool _ansiQuotes;
        private readonly CancellationToken _cancellationToken;
        private readonly IReadOnlyDictionary<string, IProperty> _columns;
        private readonly GraphExecutionScope _execution;
        private readonly CheckLexical.Prepared[] _expected;
        private readonly bool[] _matched;
        private readonly bool _noBackslashEscapes;
        private bool _disposed;
        private int _matchedCount;

        /// <summary>Compiles each declaration once and owns every reservation until disposal.</summary>
        internal Inventory(
            IReadOnlyList<string> expected,
            bool noBackslashEscapes,
            bool ansiQuotes,
            IReadOnlyDictionary<string, IProperty> columns,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            _expected = new CheckLexical.Prepared[expected.Count];
            _matched = new bool[expected.Count];
            _columns = columns;
            _execution = execution;
            _cancellationToken = cancellationToken;
            _noBackslashEscapes = noBackslashEscapes;
            _ansiQuotes = ansiQuotes;

            try
            {
                for (var index = 0; index < expected.Count; index++)
                {
                    _expected[index] = new CheckLexical.Prepared(
                        expected[index],
                        false,
                        noBackslashEscapes,
                        ansiQuotes,
                        execution,
                        cancellationToken);
                }
            }
            catch
            {
                Dispose();

                throw;
            }
        }

        /// <summary>Gets whether every declaration has a distinct accepted catalog predicate.</summary>
        internal bool Complete => _matchedCount == _expected.Length;

        /// <summary>Releases prepared declaration reservations, including partially constructed inventories.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            foreach (var expected in _expected)
            {
                // WHY: Constructor failure leaves unprepared array slots null before Dispose releases the inventory.
                // ReSharper disable once ConditionalAccessQualifierIsNonNullableAccordingToAPIContract
                expected?.Dispose();
            }
        }

        /// <summary>Parses one catalog expression and matches a still-unconsumed declaration.</summary>
        internal bool Observe(
            string sql
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _execution.Checkpoint(_cancellationToken);
            using var actual = new CheckLexical.Prepared(
                sql,
                true,
                _noBackslashEscapes,
                _ansiQuotes,
                _execution,
                _cancellationToken);

            // WHY: Exact matches across the complete inventory precede algebraic fallback, so a
            // rewritten predicate cannot consume a declaration that a later exact match requires.
            for (var index = 0; index < _expected.Length; index++)
            {
                if (!_matched[index]
                    && _expected[index]
                        .Matches(actual, _columns))
                {
                    _matched[index] = true;
                    _matchedCount++;

                    return true;
                }
            }

            if (actual.TryNormalize(out var normalized))
            {
                for (var index = 0; index < _expected.Length; index++)
                {
                    if (!_matched[index]
                        && _expected[index]
                            .TryNormalize(out var expected)
                        && StringComparer.Ordinal.Equals(expected, normalized))
                    {
                        _matched[index] = true;
                        _matchedCount++;

                        return true;
                    }
                }
            }

            return false;
        }
    }

    /// <summary>Shares SQL quote and trivia rules without interpreting arbitrary Host expressions.</summary>
    private static class CheckLexical
    {
        private static readonly string[] s_operators =
            ["<=>", "->>", "<=", ">=", "<>", "!=", "<<", ">>", "||", "&&", ":=", "->"];

        private static readonly string[] s_keywords =
        [
            "AND", "OR", "XOR", "IS", "NOT", "NULL", "TRUE", "FALSE", "BETWEEN", "IN", "LIKE", "REGEXP", "RLIKE",
            "DIV", "MOD", "CASE", "WHEN", "THEN", "ELSE", "END", "ESCAPE", "COLLATE", "AS", "USING", "INTERVAL",
            "BINARY",
        ];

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
            var result = new List<Token>();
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

                var first = position;
                var value = sql[position];
                retain(2);
                var quoted = value is '\'' or '`' or '"';
                var boundary = true switch
                {
                    _ when result.Count > 0
                        && result[^1].Kind == 'w'
                        && (quoted || (value == '(' && Keyword(result[^1].Text) is null)) => true switch
                        {
                            _ when position == before => (byte)1,
                            _ => (byte)2,
                        },
                    _ => (byte)0,
                };

                if (quoted)
                {
                    var identifier = value == '`' || (value == '"' && ansiQuotes);

                    if (!identifier
                        && catalog
                        && result.Count > 0
                        && result[^1] is { Kind: 'w', Text: var prior }
                        && prior.StartsWith('_'))
                    {
                        throw new CheckSyntaxException();
                    }

                    result.Add(
                        new Token(
                            identifier
                                ? 'i'
                                : 's',
                            Quoted(
                                sql,
                                ref position,
                                value,
                                !identifier && (catalog || !noBackslashEscapes),
                                execution,
                                cancellationToken),
                            boundary));
                }
                else if (sql
                    .AsSpan(position)
                    .StartsWith("/*", StringComparison.Ordinal))
                {
                    throw new CheckSyntaxException();
                }
                else if (WordCharacter(value))
                {
                    var number = char.IsAsciiDigit(value);

                    while (position < sql.Length
                        && (WordCharacter(sql[position])
                            || (number && sql[position] == '.')))
                    {
                        if ((position & 255) == 0)
                        {
                            execution.Checkpoint(cancellationToken);
                        }

                        position++;
                    }

                    var word = sql[first..position];

                    if (catalog
                        && word.Equals("_utf8mb4", StringComparison.OrdinalIgnoreCase)
                        && sql
                            .AsSpan(position)
                            .StartsWith("\\'", StringComparison.Ordinal))
                    {
                        result.Add(new Token('s', CatalogQuoted(sql, ref position, execution, cancellationToken), 0));
                    }
                    else if (word is ['x' or 'X' or 'b' or 'B' or 'n' or 'N']
                        && position < sql.Length
                        && sql[position] == '\'')
                    {
                        var prefix = char.ToLowerInvariant(word[0]);
                        var text = Quoted(
                            sql,
                            ref position,
                            '\'',
                            prefix == 'n'
                            && (catalog || !noBackslashEscapes),
                            execution,
                            cancellationToken);

                        if ((prefix == 'x' && text.Any(character => !char.IsAsciiHexDigit(character)))
                            || (prefix == 'b' && text.Any(character => character is not ('0' or '1'))))
                        {
                            throw new CheckSyntaxException();
                        }

                        result.Add(
                            new Token(
                                prefix,
                                prefix == 'x'
                                    ? text.ToUpperInvariant()
                                    : text,
                                0));
                    }
                    else
                    {
                        result.Add(
                            new Token(
                                number
                                    ? 'v'
                                    : 'w',
                                word,
                                0));
                    }
                }
                else
                {
                    if (value == '$')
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

                    result.Add(new Token('p', sql[first..position], boundary));
                }
            }

            if (result.Count == 0)
            {
                throw new CheckSyntaxException();
            }

            return result;
        }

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

        /// <summary>Retains one lexical representation and lazily caches its generated-algebra form.</summary>
        internal sealed class Prepared : IDisposable
        {
            private readonly bool _ansiQuotes;
            private readonly CancellationToken _cancellationToken;
            private readonly bool _catalog;
            private readonly int _end;
            private readonly GraphExecutionScope _execution;
            private readonly string _sql;
            private readonly int _start;
            private readonly List<Token>? _tokens;
            private bool _normalizationAttempted;
            private string? _normalized;
            private long _retained;

            /// <summary>Captures the exact lexical form while retaining independent fallback eligibility.</summary>
            internal Prepared(
                string sql,
                bool catalog,
                bool noBackslashEscapes,
                bool ansiQuotes,
                GraphExecutionScope execution,
                CancellationToken cancellationToken
            )
            {
                _sql = sql;
                _catalog = catalog;
                _ansiQuotes = ansiQuotes;
                _execution = execution;
                _cancellationToken = cancellationToken;
                Retain(8);

                try
                {
                    var tokens = Tokens(
                        sql,
                        catalog,
                        noBackslashEscapes,
                        ansiQuotes,
                        execution,
                        Retain,
                        cancellationToken);

                    (_start, _end) = WholeExpression(tokens, execution, cancellationToken);
                    _tokens = tokens;
                }
                catch (CheckSyntaxException)
                {
                    // WHY: The generated-algebra parser remains an independent fallback even when
                    // a native rewrite is outside the exact token representation.
                    execution.Release(_retained - 8);
                    _retained = 8;
                }
                catch
                {
                    Dispose();

                    throw;
                }
            }

            /// <summary>Returns every reservation even when lexical preparation failed partway through.</summary>
            public void Dispose()
            {
                _execution.Release(_retained);
                _retained = 0;
            }

            /// <summary>Compares prepared tokens using the installed column domains without reparsing SQL.</summary>
            internal bool Matches(
                Prepared other,
                IReadOnlyDictionary<string, IProperty> columns
            )
            {
                if (_tokens is not { } left
                    || other._tokens is not { } right
                    || _end - _start != other._end - other._start)
                {
                    return false;
                }

                for (var offset = 0; offset <= _end - _start; offset++)
                {
                    _execution.Checkpoint(_cancellationToken);
                    _execution.AcquireTransition();
                    var a = Comparable(left, _start + offset, columns);
                    var b = Comparable(right, other._start + offset, columns);

                    if (a.Kind != b.Kind
                        || a.Boundary != b.Boundary
                        || !StringComparer.Ordinal.Equals(
                            CanonicalText(left, _start + offset, columns),
                            CanonicalText(right, other._start + offset, columns)))
                    {
                        return false;
                    }
                }

                return true;
            }

            /// <summary>Parses the generated predicate algebra at most once for this representation.</summary>
            internal bool TryNormalize(
                out string? normalized
            )
            {
                if (!_normalizationAttempted)
                {
                    _normalizationAttempted = true;

                    if (CheckExpression.TryNormalize(
                        _sql,
                        _catalog,
                        _ansiQuotes,
                        _execution,
                        _cancellationToken,
                        out var value))
                    {
                        Retain(1);
                        _normalized = value;
                    }
                }

                normalized = _normalized;

                return normalized is not null;
            }

            private void Retain(
                long count
            )
            {
                _execution.Retain(count);
                _retained = checked(_retained + count);
            }
        }

        private readonly record struct Token(
            char Kind,
            string Text,
            byte Boundary
        );
    }

    /// <summary>Recognizes only the generated predicate algebra and typed constant literal productions.</summary>
    private sealed class CheckExpression
    {
        private readonly bool _ansiQuotes;
        private readonly CancellationToken _cancellationToken;
        private readonly bool _catalog;
        private readonly GraphExecutionScope _execution;
        private readonly Stack<char> _operators = new();
        private readonly string _sql;
        private readonly Stack<Node> _values = new();
        private int _position;
        private long _retained;

        private CheckExpression(
            string sql,
            bool catalog,
            bool ansiQuotes,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            _sql = sql;
            _catalog = catalog;
            _ansiQuotes = ansiQuotes;
            _execution = execution;
            _cancellationToken = cancellationToken;
        }

        internal static bool TryNormalize(
            string sql,
            bool catalog,
            bool ansiQuotes,
            GraphExecutionScope execution,
            CancellationToken cancellationToken,
            out string? normalized
        )
        {
            var parser = new CheckExpression(sql, catalog, ansiQuotes, execution, cancellationToken);

            try
            {
                normalized = parser.Parse();

                return true;
            }
            catch (CheckSyntaxException)
            {
                normalized = null;

                return false;
            }
            finally
            {
                execution.Release(parser._retained);
            }
        }

        private string Parse()
        {
            var operand = true;

            while (true)
            {
                Space();
                _execution.Checkpoint(_cancellationToken);
                _execution.AcquireTransition();

                if (_position == _sql.Length)
                {
                    break;
                }

                if (operand)
                {
                    if (Take('('))
                    {
                        Reserve();
                        _operators.Push('(');
                        continue;
                    }

                    _values.Push(Atom());
                    operand = false;
                    continue;
                }

                if (Take(')'))
                {
                    while (_operators.TryPeek(out var operation)
                        && operation != '(')
                    {
                        Reduce();
                    }

                    if (!_operators.TryPop(out var delimiter)
                        || delimiter != '(')
                    {
                        throw Unknown();
                    }

                    continue;
                }

                var next = true switch
                {
                    _ when Word("AND") => '&',
                    _ when Word("OR") => '|',
                    _ => throw Unknown(),
                };

                while (_operators.TryPeek(out var prior)
                    && prior != '('
                    && Priority(prior) >= Priority(next))
                {
                    Reduce();
                }

                Reserve();
                _operators.Push(next);
                operand = true;
            }

            if (operand)
            {
                throw Unknown();
            }

            while (_operators.Count != 0)
            {
                Reduce();
            }

            if (_values.Count != 1)
            {
                throw Unknown();
            }

            return Canonicalize(_values.Pop());
        }

        /// <summary>Canonicalizes an already parsed tree without changing token or operator-stack semantics.</summary>
        private static string Canonicalize(
            Node root
        )
        {
            var pending = new Stack<(Node Value, bool Exit)>();
            pending.Push((root, false));

            while (pending.TryPop(out var current))
            {
                if (current.Value.Children is not { } children)
                {
                    continue;
                }

                if (!current.Exit)
                {
                    pending.Push((current.Value, true));

                    // WHY: Push child nodes in their current order so the existing stack traversal completes before
                    // canonical sorting.
                    // ReSharper disable once ForCanBeConvertedToForeach
                    for (var index = 0; index < children.Count; index++)
                    {
                        pending.Push((children[index], false));
                    }

                    continue;
                }

                children.Sort(static (left, right) => StringComparer.Ordinal.Compare(left.Canonical, right.Canonical));
                current.Value.Canonical = current.Value.Operation
                    + "("
                    + string.Join(
                        ',',
                        children.Select(child => child.Canonical))
                    + ")";
            }

            return root.Canonical;
        }

        private Node Atom()
        {
            Space();
            var column = true switch
            {
                _ when Peek('`') => Quoted('`', false),
                _ when _ansiQuotes && Peek('"') => Quoted('"', false),
                _ => throw Unknown(),
            };

            string predicate;

            if (Word("IS"))
            {
                if (!Word("NOT")
                    || !Word("NULL"))
                {
                    throw Unknown();
                }

                predicate = "required";
            }
            else
            {
                if (!Take('='))
                {
                    throw Unknown();
                }

                predicate = Literal();
            }

            Reserve();

            return new Node('\0', Encode(column) + ":" + predicate, null);
        }

        private string Literal()
        {
            var parentheses = 0;

            while (Take('('))
            {
                _execution.Checkpoint(_cancellationToken);
                _execution.AcquireTransition();

                if (++parentheses > 2)
                {
                    throw Unknown();
                }
            }

            var result = LiteralValue();

            if (Word("COLLATE"))
            {
                result += ":collate:"
                    + Encode(
                        Identifier()
                            .ToLowerInvariant());
            }

            while (parentheses-- > 0)
            {
                if (!Take(')'))
                {
                    throw Unknown();
                }
            }

            return result;
        }

        private string LiteralValue()
        {
            Space();

            if (_position == _sql.Length)
            {
                throw Unknown();
            }

            if (_sql[_position] == '\'')
            {
                return "string:" + Encode(Quoted('\'', _catalog));
            }

            if (_catalog && Word("_utf8mb4"))
            {
                return "string:"
                    + Encode(
                        CheckLexical.CatalogQuoted(
                            _sql,
                            ref _position,
                            _execution,
                            _cancellationToken));
            }

            if (Word("CHAR"))
            {
                return Character();
            }

            if (Word("CONVERT"))
            {
                if (!Take('('))
                {
                    throw Unknown();
                }

                var nested = Word("CONVERT");

                if (nested && !Take('('))
                {
                    throw Unknown();
                }

                var converted = HexString();

                if (nested)
                {
                    converted = ConversionEnd(converted);
                }

                return ConversionEnd(converted);
            }

            if (Word("DATE"))
            {
                return "date:" + Encode(Quoted('\'', _catalog));
            }

            if (Word("TIME"))
            {
                return "time:" + Encode(Quoted('\'', _catalog));
            }

            if (Word("TIMESTAMP"))
            {
                return "timestamp:" + Encode(Quoted('\'', _catalog));
            }

            if (Word("NULL"))
            {
                return "null";
            }

            if (Peek('X')
                || Peek('x'))
            {
                return "hex-string:" + HexString();
            }

            if (_position + 1 < _sql.Length
                && _sql[_position] == '0'
                && _sql[_position + 1] is 'x' or 'X')
            {
                _position += 2;
                var start = _position;

                while (_position < _sql.Length
                    && char.IsAsciiHexDigit(_sql[_position]))
                {
                    _position++;
                }

                if (start == _position)
                {
                    throw Unknown();
                }

                return "hex-hybrid:"
                    + _sql[start.._position]
                        .ToUpperInvariant();
            }

            var first = _position;

            if (Take('+')
                || Take('-'))
            {
                Space();
            }

            while (_position < _sql.Length
                && char.IsAsciiDigit(_sql[_position]))
            {
                _position++;
            }

            var digits = _position;

            if (Take('.'))
            {
                while (_position < _sql.Length
                    && char.IsAsciiDigit(_sql[_position]))
                {
                    _position++;
                }
            }

            var approximate = Take('E') || Take('e');

            if (approximate)
            {
                if (Take('+')
                    || Take('-'))
                {
                    Space();
                }

                var exponent = _position;

                while (_position < _sql.Length
                    && char.IsAsciiDigit(_sql[_position]))
                {
                    _position++;
                }

                if (exponent == _position)
                {
                    throw Unknown();
                }
            }

            if (digits == first
                || (digits == first + 1 && _sql[first] is '+' or '-'))
            {
                throw Unknown();
            }

            var number = _sql[first.._position]
                .Replace(" ", string.Empty, StringComparison.Ordinal);

            return approximate switch
                {
                    true => "real:",
                    _ when number.Contains('.') => "decimal:",
                    _ => "integer:",
                }
                + number.ToUpperInvariant();
        }

        private string ConversionEnd(
            string value
        )
        {
            if (!Word("USING"))
            {
                throw Unknown();
            }

            var charset = Identifier()
                .ToLowerInvariant();

            if (!Take(')'))
            {
                throw Unknown();
            }

            return "convert:" + Encode(charset) + ":" + value;
        }

        private string HexString()
        {
            Space();
            var hybrid = Take('0') && (Take('x') || Take('X'));

            if (!hybrid
                && (!(Take('X') || Take('x')) || !Take('\'')))
            {
                throw Unknown();
            }

            var start = _position;

            while (_position < _sql.Length
                && char.IsAsciiHexDigit(_sql[_position]))
            {
                _position++;
            }

            var length = _position - start;

            if ((length & 1) != 0
                || (hybrid && length == 0)
                || (!hybrid && !Take('\'')))
            {
                throw Unknown();
            }

            return _sql
                .Substring(start, length)
                .ToUpperInvariant();
        }

        private string Character()
        {
            if (!Take('('))
            {
                throw Unknown();
            }

            var hexadecimal = new StringBuilder();

            if (!Word("NULL"))
            {
                do
                {
                    Space();
                    _execution.Checkpoint(_cancellationToken);
                    _execution.AcquireTransition();
                    var first = _position;

                    while (_position < _sql.Length
                        && char.IsAsciiDigit(_sql[_position]))
                    {
                        _position++;
                    }

                    if (!byte.TryParse(
                        _sql.AsSpan(first, _position - first),
                        NumberStyles.None,
                        CultureInfo.InvariantCulture,
                        out var value))
                    {
                        throw Unknown();
                    }

                    hexadecimal.Append(value.ToString("X2", CultureInfo.InvariantCulture));
                } while (Take(','));
            }

            var charset = Word("USING")
                ? Identifier()
                    .ToLowerInvariant()
                : "binary";

            if (!Take(')'))
            {
                throw Unknown();
            }

            return "char:" + Encode(charset) + ":" + hexadecimal;
        }

        private string Identifier()
        {
            Space();

            if (Peek('`'))
            {
                return Quoted('`', false);
            }

            if (_ansiQuotes && Peek('"'))
            {
                return Quoted('"', false);
            }

            var start = _position;

            while (_position < _sql.Length
                && (char.IsLetterOrDigit(_sql[_position]) || _sql[_position] is '_' or '$'))
            {
                _position++;
            }

            return start != _position
                ? _sql[start.._position]
                : throw Unknown();
        }

        private string Quoted(
            char delimiter,
            bool escapes
        )
        {
            Space();

            return CheckLexical.Quoted(_sql, ref _position, delimiter, escapes, _execution, _cancellationToken);
        }

        private bool Word(
            string word
        )
        {
            Space();

            if (!_sql
                .AsSpan(_position)
                .StartsWith(word, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var end = _position + word.Length;

            if (end < _sql.Length
                && (char.IsLetterOrDigit(_sql[end]) || _sql[end] is '_' or '$'))
            {
                return false;
            }

            _position = end;

            return true;
        }

        private bool Take(
            char value
        )
        {
            Space();

            if (_position == _sql.Length
                || _sql[_position] != value)
            {
                return false;
            }

            _position++;

            return true;
        }

        private bool Peek(
            char value
        ) => _position < _sql.Length && _sql[_position] == value;

        private void Space() => CheckLexical.Space(_sql, ref _position, _execution, _cancellationToken);

        private void Reduce()
        {
            if (!_operators.TryPop(out var operation)
                || operation is not ('&' or '|')
                || !_values.TryPop(out var right)
                || !_values.TryPop(out var left))
            {
                throw Unknown();
            }

            if (left.Operation != operation)
            {
                Reserve();
                left = new Node(operation, string.Empty, [left]);
            }

            if (right.Operation == operation)
            {
                left.Children!.AddRange(right.Children!);
            }
            else
            {
                left.Children!.Add(right);
            }

            _values.Push(left);
        }

        private void Reserve()
        {
            _execution.Retain(4);
            _retained = checked(_retained + 4);
        }

        private static int Priority(
            char operation
        ) => operation == '&'
            ? 2
            : 1;

        private static string Encode(
            string value
        ) => value.Length.ToString(CultureInfo.InvariantCulture) + ":" + value;

        private static CheckSyntaxException Unknown() => new();

        private sealed class Node
        {
            public Node(
                char operation,
                string canonical,
                List<Node>? children
            )
            {
                Operation = operation;
                Canonical = canonical;
                Children = children;
            }

            internal char Operation { get; }
            internal string Canonical { get; set; }
            internal List<Node>? Children { get; }
        }
    }

    private sealed class CheckSyntaxException : Exception;
}
