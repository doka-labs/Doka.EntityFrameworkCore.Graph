namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphCheckGrammar
{
    private static partial class CheckLexical
    {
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
    }
}
