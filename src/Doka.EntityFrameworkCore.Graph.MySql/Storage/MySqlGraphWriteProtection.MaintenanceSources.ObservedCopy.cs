namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Builds observed-row copies with exact source predicates and original retained-record ownership.</summary>
internal sealed partial class MySqlGraphWriteProtection
{
    /// <summary>Closes one current canonical-page copy over its actual observed inputs and owned target.</summary>
    internal sealed class ObservedCopy : IDisposable
    {
        private readonly GraphBinding _binding;
        private readonly CurrentPage _page;
        private readonly List<MySqlGraphParameter> _parameters;
        private readonly long _retained;
        private readonly MySqlGraphObservedRelation.CopyTarget _target;
        private readonly MySqlGraphWriterSourceQuery.BoundRoot.CurrentView _view;
        private bool _disposed;

        private ObservedCopy(
            CurrentPage page,
            MySqlGraphObservedRelation.CopyTarget target,
            GraphBinding binding,
            MySqlGraphWriterSourceQuery.BoundRoot.CurrentView view,
            string sql,
            List<MySqlGraphParameter> parameters,
            long retained
        )
        {
            _page = page;
            _target = target;
            _binding = binding;
            _view = view;
            Sql = sql;
            _parameters = parameters;
            _retained = retained;
            Parameters = parameters.AsReadOnly();
        }

        internal MySqlGraphMutationScope Frame => _view.Frame;
        internal GraphModelDescriptor Definition => _binding.Descriptor;
        private GraphSourceDescriptor Source => _page.Source;
        internal string Sql { get; }
        internal IReadOnlyList<MySqlGraphParameter> Parameters { get; }

        /// <summary>Releases copied native input profiles without disposing the borrowed source or target.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _parameters.Clear();
            Frame.Execution.Release(_retained);
        }

        internal static ObservedCopy Create(
            CurrentPage page,
            MySqlGraphObservedRelation.CopyTarget target,
            CancellationToken cancellationToken
        )
        {
            var protection = page.Owner.Protection;
            var frame = protection.Frame;
            var binding = protection.Binding;
            page.RequireCanonicalPurpose(target.Purpose);
            target.RequireCurrent(frame, binding, page);
            var locator = MySqlGraphSourceQuery.Locator(page.Source);
            var retained = checked(1L + (long)page.Count * locator.Count);
            frame.Execution.Retain(retained);
            List<MySqlGraphParameter>? abandonedParameters = null;
            ObservedCopy? copy = null;

            try
            {
                var view = page.CurrentView;
                List<MySqlGraphParameter> parameters = [];
                abandonedParameters = parameters;
                var source = view.CopySourceSql(target, parameters);
                var helper = frame.Lease.Context.GetService<ISqlGenerationHelper>();
                var table = protection.SourceWitnesses.ModelTable(page.Source.Metadata);
                var uses = locator
                    .Select((property, index) => (Input: index, Property: property))
                    .ToArray();

                var predicates = new string[page.Count];
                MySqlGraphNativeReadDependency.RowInputs? first = null;

                for (var row = 0; row < page.Count; row++)
                {
                    frame.Execution.Checkpoint(cancellationToken);
                    var inputs = page.NativeInputs(page[row]);

                    if (first is null)
                    {
                        first = inputs;
                    }
                    else
                    {
                        first.RequireSameSourcePage(inputs);
                    }

                    predicates[row] = MySqlGraphSourceQuery.NativeInputPredicate(table, "p", inputs, uses, parameters);
                }

                var operation = Parameter(parameters, target.OperationProperty, target.OperationId, "copyOperation");
                var sequence = Parameter(parameters, target.SequenceProperty, target.FirstSequence, "copySequence");
                var sql = BuildSql(
                    target,
                    source,
                    table,
                    helper,
                    predicates,
                    operation,
                    sequence);

                copy = new ObservedCopy(
                    page,
                    target,
                    binding,
                    view,
                    sql,
                    parameters,
                    retained);

                copy.RequireCurrent();

                return copy;
            }
            catch (Exception primary)
            {
                Exception? failure;

                if (copy is null)
                {
                    failure = MySqlGraphMutationCleanup.Release(frame.Boundary, frame.Execution, retained, primary);
                }
                else
                {
                    var cleanup = GraphReadCleanup.Capture(copy, null);
                    failure = cleanup is null
                        ? primary
                        : MySqlGraphMutationCleanup.Append(frame.Boundary, primary, cleanup);
                }

                abandonedParameters?.Clear();
                GraphReadCleanup.Throw(failure);

                throw;
            }
        }

        internal void RequireCurrent()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _view.RequireCurrent(Frame, Definition, Source);
            _page.RequireCanonicalPurpose(_target.Purpose);
            _target.RequireCurrent(Frame, _binding, _page);
            _page.NativeRelation.RequireCurrent(Frame, Definition);
        }

        /// <summary>Records original native completion before any later forward-capability validation.</summary>
        internal void CompleteNative(
            int originalCount
        ) => _target.Complete(originalCount);

        /// <summary>Renders the observed copy with the exact source, carrier and row-predicate order.</summary>
        private static string BuildSql(
            MySqlGraphObservedRelation.CopyTarget target,
            string source,
            MySqlGraphMutationTable table,
            ISqlGenerationHelper helper,
            string[] predicates,
            string operation,
            string sequence
        )
        {
            var sql = new StringBuilder("INSERT INTO ")
                .Append(target.Table.Address)
                .Append(" (")
                .Append(helper.DelimitIdentifier(target.OperationProperty.Name))
                .Append(", ")
                .Append(helper.DelimitIdentifier(target.SequenceProperty.Name));

            // WHY: Append carrier columns in the same captured field order used by the source projection below.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var fieldIndex = 0; fieldIndex < target.Fields.Count; fieldIndex++)
            {
                var field = target.Fields[fieldIndex];

                sql
                    .Append(", ")
                    .Append(helper.DelimitIdentifier(field.Carrier.Name));
            }

            sql
                .Append(") SELECT ")
                .Append(operation)
                .Append(", ")
                .Append(sequence)
                .Append(" + CASE ");

            for (var row = 0; row < predicates.Length; row++)
            {
                sql
                    .Append("WHEN ")
                    .Append(predicates[row])
                    .Append(" THEN ")
                    .Append(row.ToString(CultureInfo.InvariantCulture))
                    .Append(' ');
            }

            sql.Append("ELSE -1 END");

            // WHY: Append source expressions in the same captured field order as the preceding carrier columns.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var fieldIndex = 0; fieldIndex < target.Fields.Count; fieldIndex++)
            {
                var field = target.Fields[fieldIndex];

                sql
                    .Append(", ")
                    .Append(table.Column(field.Origin, "p"));
            }

            sql
                .Append(" FROM (\n")
                .Append(source)
                .Append("\n) AS p WHERE (")
                .AppendJoin(" OR ", predicates)
                .Append(')');

            return sql.ToString();
        }

        // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
        // object.
        private static string Parameter(
            List<MySqlGraphParameter> parameters,
            IProperty property,
            object value,
            string role
        )
        {
            var name = role + parameters.Count.ToString(CultureInfo.InvariantCulture);
            parameters.Add(
                new MySqlGraphParameter(
                    name,
                    property.GetRelationalTypeMapping(),
                    MySqlGraphProjection.Snapshot(property, value),
                    false));

            return $$"""@{{name}}""";
        }
    }
}
