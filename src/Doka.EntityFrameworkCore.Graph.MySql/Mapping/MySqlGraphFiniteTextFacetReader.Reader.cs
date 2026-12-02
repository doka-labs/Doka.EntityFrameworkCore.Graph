namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphFiniteTextFacetReader
{
    private ref struct Reader
    {
        private readonly ReadOnlySpan<char> _text;
        private readonly bool _escapes;
        private readonly List<string>? _members;
        private readonly IReadOnlyList<string>? _comparison;
        private readonly bool _catalog;
        private int _position;
        private bool _membersMatch;

        internal Reader(
            ReadOnlySpan<char> text,
            bool escapes,
            List<string>? members = null,
            bool catalog = false,
            IReadOnlyList<string>? comparison = null
        )
        {
            _text = text;
            _escapes = escapes;
            _members = members;
            _comparison = comparison;
            _catalog = catalog;
            _position = 0;
            _membersMatch = true;
            IsSet = false;
            MemberCount = 0;
        }

        internal bool IsSet { get; private set; }
        internal int MemberCount { get; private set; }
        internal bool MembersMatch => _membersMatch && _comparison?.Count == MemberCount;

        internal bool TryRead(
            out MySqlFiniteTextFacet facet
        )
        {
            facet = default;
            var token = Identifier();
            var set = token.Equals("set", StringComparison.OrdinalIgnoreCase);
            IsSet = set;

            if ((!set && !token.Equals("enum", StringComparison.OrdinalIgnoreCase))
                || !Take('('))
            {
                return false;
            }

            var count = 0;
            var maximum = 0;
            var total = 0;

            do
            {
                if (!Member(set, out var length)
                    || count == int.MaxValue
                    || total > int.MaxValue - length)
                {
                    return false;
                }

                count++;
                MemberCount = count;
                total += length;
                maximum = Math.Max(maximum, length);
            } while (Take(','));

            if (!Take(')')
                || (set && total > int.MaxValue - (count - 1)))
            {
                return false;
            }

            if (!TryReadAttributes(out var characterSet, out var collation))
            {
                return false;
            }

            facet = new MySqlFiniteTextFacet(
                set
                    ? total + count - 1
                    : maximum,
                characterSet,
                collation);

            return true;
        }

        private bool Member(
            bool set,
            out int length
        )
        {
            length = 0;
            var lastNonSpace = 0;
            var any = false;
            var decoded = _members is null && _comparison is null
                ? null
                : new StringBuilder();

            Span<char> scalarBuffer = stackalloc char[2];
            SkipWhite();

            while (_position < _text.Length
                && _text[_position] is '\'' or '"'
                && (!_catalog || _text[_position] == '\''))
            {
                any = true;

                if (!ReadQuoted(set, ref length, ref lastNonSpace, decoded, scalarBuffer))
                {
                    return false;
                }

                SkipWhite();

                if (_catalog)
                {
                    break;
                }
            }

            // WHY: Both native engines discard declaration-end ASCII spaces from finite members.
            length = lastNonSpace;

            if (any && decoded is not null)
            {
                AddMember(decoded);
            }

            return any;
        }

        private bool TryReadAttributes(
            out string? characterSet,
            out string? collation
        )
        {
            characterSet = null;
            collation = null;

            if (_catalog && !AtEnd())
            {
                return false;
            }

            while (!AtEnd())
            {
                var attribute = Identifier();

                if (attribute.Equals("character", StringComparison.OrdinalIgnoreCase))
                {
                    if (!Identifier()
                        .Equals("set", StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }
                }
                else if (!attribute.Equals("charset", StringComparison.OrdinalIgnoreCase)
                    && !attribute.Equals("collate", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                _ = Take('=');
                var name = DomainIdentifier();

                if (name is null)
                {
                    return false;
                }

                if (attribute.Equals("collate", StringComparison.OrdinalIgnoreCase))
                {
                    if (collation is not null
                        && !StringComparer.OrdinalIgnoreCase.Equals(collation, name))
                    {
                        return false;
                    }

                    collation = name;
                }
                else
                {
                    if (characterSet is not null
                        && !StringComparer.OrdinalIgnoreCase.Equals(characterSet, name))
                    {
                        return false;
                    }

                    characterSet = name;
                }
            }

            return true;
        }

        /// <summary>Reads one quoted segment of a finite member; returns false when it is malformed or open.</summary>
        private bool ReadQuoted(
            bool set,
            ref int length,
            ref int lastNonSpace,
            StringBuilder? decoded,
            scoped Span<char> scalarBuffer
        )
        {
            var quote = _text[_position++];
            var closed = false;

            while (_position < _text.Length)
            {
                if (_text[_position] == quote)
                {
                    _position++;

                    if (_position < _text.Length
                        && _text[_position] == quote)
                    {
                        _position++;
                        length++;
                        lastNonSpace = length;
                        decoded?.Append(quote);
                        continue;
                    }

                    closed = true;
                    break;
                }

                var escaped = _escapes && _text[_position] == '\\';

                if (escaped)
                {
                    _position++;
                }

                if (_position == _text.Length
                    || Rune.DecodeFromUtf16(
                        _text[_position..],
                        out var scalar,
                        out var consumed)
                    != OperationStatus.Done)
                {
                    return false;
                }

                _position += consumed;

                if (escaped
                    && _catalog
                    && scalar.Value is not ('\\' or '0' or 'n' or 'r'))
                {
                    return false;
                }

                if (set && scalar.Value == ',')
                {
                    return false;
                }

                // WHY: Percent/underscore escapes retain the slash outside LIKE patterns.
                length += escaped && scalar.Value is '%' or '_'
                    ? 2
                    : 1;

                if (decoded is not null)
                {
                    if (escaped
                        && !_catalog
                        && scalar.Value is '%' or '_')
                    {
                        decoded.Append('\\');
                    }

                    if (escaped && scalar.Value is '0' or 'b' or 'n' or 'r' or 't' or 'Z')
                    {
                        decoded.Append(MySqlGraphSqlStringLexical.DecodeEscape((char)scalar.Value));
                    }
                    else
                    {
                        var written = scalar.EncodeToUtf16(scalarBuffer);
                        decoded.Append(scalarBuffer[..written]);
                    }
                }

                if (scalar.Value != ' ')
                {
                    lastNonSpace = length;
                }
            }

            return closed;
        }

        private void AddMember(
            StringBuilder decoded
        )
        {
            while (!_catalog
                && decoded.Length > 0
                && decoded[^1] == ' ')
            {
                decoded.Length--;
            }

            _members?.Add(decoded.ToString());

            if (_comparison is not null)
            {
                // WHY: Compare one decoded member at a time. Reconstructing both full model
                // interpretations would retain another domain-sized list during qualification.
                _membersMatch &= MemberCount < _comparison.Count
                    && SameMember(decoded, _comparison[MemberCount]);
            }
        }

        private static bool SameMember(
            StringBuilder decoded,
            string actual
        )
        {
            if (decoded.Length != actual.Length)
            {
                return false;
            }

            var position = 0;

            foreach (var chunk in decoded.GetChunks())
            {
                if (!chunk.Span.SequenceEqual(actual.AsSpan(position, chunk.Length)))
                {
                    return false;
                }

                position += chunk.Length;
            }

            return true;
        }

        private string? DomainIdentifier()
        {
            SkipWhite();
            var quote = _position < _text.Length && _text[_position] is '`' or '\'' or '"'
                ? _text[_position++]
                : '\0';

            var start = _position;

            while (_position < _text.Length
                && IsIdentifier(_text[_position]))
            {
                _position++;
            }

            var value = _text[start.._position];

            if (value.IsEmpty
                || (quote != '\0' && (_position == _text.Length || _text[_position++] != quote)))
            {
                return null;
            }

            return value.ToString();
        }

        private ReadOnlySpan<char> Identifier()
        {
            SkipWhite();
            var start = _position;

            while (_position < _text.Length
                && IsIdentifier(_text[_position]))
            {
                _position++;
            }

            return _text[start.._position];
        }

        private bool Take(
            char value
        )
        {
            SkipWhite();

            if (_position == _text.Length
                || _text[_position] != value)
            {
                return false;
            }

            _position++;

            return true;
        }

        private bool AtEnd()
        {
            SkipWhite();

            return _position == _text.Length;
        }

        private void SkipWhite()
        {
            while (_position < _text.Length
                && _text[_position] is ' ' or '\t' or '\r' or '\n' or '\f' or '\v')
            {
                _position++;
            }
        }

        private static bool IsIdentifier(
            char value
        ) => char.IsAsciiLetterOrDigit(value) || value == '_';
    }
}
