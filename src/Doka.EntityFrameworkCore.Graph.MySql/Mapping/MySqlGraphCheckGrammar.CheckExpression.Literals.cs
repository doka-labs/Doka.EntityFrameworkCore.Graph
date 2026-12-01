namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphCheckGrammar
{
    private sealed partial class CheckExpression
    {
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
                return Conversion();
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
                return HexHybrid();
            }

            return Number();
        }

        private string Conversion()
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

        private string HexHybrid()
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

        private string Number()
        {
            var first = _position;

            if (Take('+')
                || Take('-'))
            {
                Space();
            }

            SkipDigits();
            var digits = _position;

            if (Take('.'))
            {
                SkipDigits();
            }

            var approximate = Take('E') || Take('e');

            if (approximate)
            {
                Exponent();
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

        private void Exponent()
        {
            if (Take('+')
                || Take('-'))
            {
                Space();
            }

            var exponent = _position;
            SkipDigits();

            if (exponent == _position)
            {
                throw Unknown();
            }
        }

        private void SkipDigits()
        {
            while (_position < _sql.Length
                && char.IsAsciiDigit(_sql[_position]))
            {
                _position++;
            }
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
    }
}
