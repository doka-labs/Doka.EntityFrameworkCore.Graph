namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphCheckGrammar
{
    private sealed partial class CheckExpression
    {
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
    }
}
