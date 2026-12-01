namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphNativeColumnFacts
{
    private sealed class StagePlan
    {
        private readonly GraphBinding _binding;
        private readonly MySqlGraphMutationScope _frame;
        private readonly GraphObservedRelationLayout _layout;
        private readonly long _retained;
        private readonly ProtectedColumns _source;
        private bool _released;

        private StagePlan(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphObservedRelationLayout layout,
            ProtectedColumns source,
            long retained
        )
        {
            _frame = frame;
            _binding = binding;
            _layout = layout;
            _source = source;
            _retained = retained;
            Names = new string[checked(layout.Fields.Count + 2)];
            Sources = new Column[layout.Fields.Count];
        }

        internal string[] Names { get; }
        internal Column[] Sources { get; }
        internal List<StageIndex> Indexes { get; } = [];
        internal string Sql { get; private set; } = string.Empty;

        internal static StagePlan Create(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphObservedRelationLayout layout,
            ProtectedColumns source,
            CancellationToken cancellationToken
        )
        {
            RequireDefinition(frame, binding, cancellationToken);
            layout.RequireDefinition(binding.Descriptor);
            var retained = checked(4L
                + 3L * layout.Fields.Count
                + layout.PrimaryKey.Count
                + layout.PrincipalKey.Count
                + layout.CanonicalKey.Count);

            frame.Execution.Retain(retained);
            StagePlan? plan = null;
            try
            {
                plan = new StagePlan(frame, binding, layout, source, retained);
                plan.RequireCurrent(frame, binding, layout, source, cancellationToken);
                var helper = binding.Context.GetService<ISqlGenerationHelper>();
                plan.Names[0] = layout.OperationId.Name;
                plan.Names[1] = layout.Sequence.Name;
                var sql = new StringBuilder();
                sql
                    .Append(helper.DelimitIdentifier(plan.Names[0]))
                    .Append(' ')
                    .Append(
                        layout.OperationId.GetRelationalTypeMapping()
                            .StoreType)
                    .Append(" NOT NULL,")
                    .Append(helper.DelimitIdentifier(plan.Names[1]))
                    .Append(" BIGINT NOT NULL");

                plan.AppendFields(
                    sql,
                    helper,
                    frame,
                    binding,
                    layout,
                    source,
                    cancellationToken);

                plan.Indexes.Add(new StageIndex("PRIMARY", true, [plan.Names[0], plan.Names[1]]));
                plan.AddIndex("Source", true, layout.PrimaryKey);
                plan.AddIndex("Principal", false, layout.PrincipalKey);
                plan.AddIndex("Canonical", false, layout.CanonicalKey);

                plan.AppendIndexes(sql, helper);

                plan.Sql = sql.ToString();
                plan.RequireCurrent(frame, binding, layout, source, cancellationToken);

                return plan;
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(
                    plan?.Release(primary)
                    ?? MySqlGraphMutationCleanup.Release(frame.Boundary, frame.Execution, retained, primary));

                throw;
            }
        }

        private void AppendFields(
            StringBuilder sql,
            ISqlGenerationHelper helper,
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphObservedRelationLayout layout,
            ProtectedColumns source,
            CancellationToken cancellationToken
        )
        {
            for (var index = 0; index < layout.Fields.Count; index++)
            {
                frame.Execution.AcquireTransition();
                var field = layout.Fields[index];
                var column = source.RequireSource(frame, binding.Descriptor, layout.Source, field.Origin);
                Names[index + 2] = field.Carrier.Name;
                Sources[index] = column;
                sql
                    .Append(',')
                    .Append(helper.DelimitIdentifier(field.Carrier.Name))
                    .Append(' ');

                AppendStageType(sql, column, frame, cancellationToken);
                sql.Append(
                    column.Nullable
                        ? " NULL"
                        : " NOT NULL");

                if (column.DataType.Equals("timestamp", StringComparison.OrdinalIgnoreCase))
                {
                    // WHY: The unused fixed value suppresses legacy automatic TIMESTAMP updates.
                    sql
                        .Append(" DEFAULT ")
                        .Append(MySqlGraphStageColumnPolicy.RequiredDefaultSql(column) ?? "NULL");
                }
            }
        }

        private void AppendIndexes(
            StringBuilder sql,
            ISqlGenerationHelper helper
        )
        {
            // WHY: Emit native staging indexes in planned sequence while retaining each declared column tuple.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var indexPosition = 0; indexPosition < Indexes.Count; indexPosition++)
            {
                var index = Indexes[indexPosition];

                sql
                    .Append(',')
                    .Append(
                        true switch
                        {
                            _ when index.Name == "PRIMARY" => "PRIMARY KEY",
                            _ when index.Unique => $$"""UNIQUE KEY {{helper.DelimitIdentifier(index.Name)}}""",
                            _ => $$"""KEY {{helper.DelimitIdentifier(index.Name)}}""",
                        })
                    .Append(" (")
                    .Append(string.Join(',', index.Columns.Select(helper.DelimitIdentifier)))
                    .Append(')');
            }
        }

        private void AddIndex(
            string name,
            bool unique,
            IReadOnlyList<int> fields
        )
        {
            if (fields.Count == 0)
            {
                return;
            }

            if (fields.Count > 32
                || fields.Any(index => index < 0 || index >= _layout.Fields.Count))
            {
                throw Unsupported("The complete staging index exceeds its exact native field inventory.");
            }

            var columns = fields
                .Select(index => Names[index + 2])
                .ToArray();

            if (Indexes.All(index => !index.Columns.SequenceEqual(columns)))
            {
                Indexes.Add(new StageIndex(name, unique, columns));
            }
        }

        internal void RequireCurrent(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphObservedRelationLayout layout,
            ProtectedColumns source,
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_released, this);
            RequireDefinition(frame, binding, cancellationToken);
            if (!ReferenceEquals(frame, _frame)
                || !ReferenceEquals(binding, _binding)
                || !ReferenceEquals(layout, _layout)
                || !ReferenceEquals(source, _source)
                || layout.PrimaryKey.Count == 0
                || layout.Fields.Count == 0)
            {
                throw Unsupported("The staging layout lost its actual declared source and purpose metadata.");
            }

            layout.RequireDefinition(binding.Descriptor);
            source.RequireCurrent(frame);

            // WHY: Require every copied field against the same current source-column owner before staging use.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var fieldIndex = 0; fieldIndex < layout.Fields.Count; fieldIndex++)
            {
                var field = layout.Fields[fieldIndex];

                _ = source.RequireSource(frame, binding.Descriptor, layout.Source, field.Origin);
            }
        }

        internal void RequireProducer(
            int ordinal,
            ShownColumn column,
            CancellationToken cancellationToken
        )
        {
            if (column.Extra != string.Empty)
            {
                throw Unsupported("The actual staging field has a generated, automatic or update producer.");
            }

            if (ordinal < 2)
            {
                var mapping = (ordinal == 0
                    ? _layout.OperationId
                    : _layout.Sequence).GetRelationalTypeMapping();

                var matches = ordinal == 0
                    ? StringComparer.OrdinalIgnoreCase.Equals(column.Type, mapping.StoreType)
                    : column.Type is "bigint" or "bigint(20)";

                if (!matches
                    || column.Nullable
                    || column.Collation is not null
                    || column.Default is not null)
                {
                    throw Unsupported("The actual staging operation or sequence domain differs from its mapping.");
                }

                return;
            }

            if (!MySqlGraphStageColumnPolicy.MatchesNativeProducer(
                Sources[ordinal - 2],
                column.Default,
                column.Extra,
                string.Empty,
                _frame.Execution,
                cancellationToken))
            {
                throw Unsupported("The actual staging field differs from its closed unused-default policy.");
            }
        }

        internal Exception? Release(
            Exception? primary
        )
        {
            if (_released)
            {
                return primary;
            }

            _released = true;
            Array.Clear(Sources);
            Array.Clear(Names);
            Indexes.Clear();
            Sql = string.Empty;

            return MySqlGraphMutationCleanup.Release(_frame.Boundary, _frame.Execution, _retained, primary);
        }
    }
}
