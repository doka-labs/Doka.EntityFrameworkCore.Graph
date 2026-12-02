namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphCheckGrammar
{
    /// <summary>Recognizes only the generated predicate algebra and typed constant literal productions.</summary>
    private sealed partial class CheckExpression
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
                    CloseGroup();
                    continue;
                }

                PushOperator(
                    true switch
                    {
                        _ when Word("AND") => '&',
                        _ when Word("OR") => '|',
                        _ => throw Unknown(),
                    });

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

        private void CloseGroup()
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
        }

        private void PushOperator(
            char next
        )
        {
            while (_operators.TryPeek(out var prior)
                && prior != '('
                && Priority(prior) >= Priority(next))
            {
                Reduce();
            }

            Reserve();
            _operators.Push(next);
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
}
