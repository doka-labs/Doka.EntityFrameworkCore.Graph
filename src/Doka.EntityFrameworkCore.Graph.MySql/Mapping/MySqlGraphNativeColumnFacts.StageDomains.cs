namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphNativeColumnFacts
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    /// <summary>Owns copied native domains without granting row participation or Host source permission.</summary>
    internal sealed partial class StageDomains : IDisposable
    {
        private readonly GraphBinding _binding;
        private readonly Column[] _columns;
        private readonly MySqlGraphMutationScope _frame;
        private readonly GraphObservedRelationLayout _layout;
        private readonly StagePlan? _plan;
        private readonly InstalledPreparation? _preparation;
        private readonly ProtectedColumns _source;
        private bool _disposed;

        private StageDomains(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphObservedTable table,
            GraphObservedRelationLayout layout,
            ProtectedColumns source,
            StagePlan plan,
            Column[] columns
        )
        {
            _frame = frame;
            _binding = binding;
            Table = table;
            _layout = layout;
            _source = source;
            _plan = plan;
            _columns = columns;
        }

        internal MySqlGraphObservedTable Table { get; }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            var failure = _preparation?.Release(null);
            GraphReadCleanup.Throw(Release(_frame, Table, _plan, _columns, failure));
        }

        /// <summary>Creates only the exact native-domain image, then observes the genuine owned destination.</summary>
        internal static async ValueTask<StageDomains> CreateTemporaryAsync(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphObservedRelationLayout layout,
            ProtectedColumns sourceColumns,
            MySqlGraphTemporaryWorkspace workspace,
            string role,
            CancellationToken cancellationToken
        )
        {
            var plan = StagePlan.Create(frame, binding, layout, sourceColumns, cancellationToken);
            MySqlGraphObservedTable? table = null;

            try
            {
                var actual = await workspace
                    .CreateRoleAsync(role, plan.Sql, cancellationToken)
                    .ConfigureAwait(false);

                table = MySqlGraphObservedTable.FromTemporary(frame, binding, actual);

                return await ReadCoreAsync(
                        frame,
                        binding,
                        table,
                        layout,
                        sourceColumns,
                        plan,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(Release(frame, table, plan, null, primary));

                throw;
            }
        }

        internal static async ValueTask<StageDomains> ReadAsync(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphObservedTable table,
            GraphObservedRelationLayout layout,
            ProtectedColumns sourceColumns,
            CancellationToken cancellationToken
        )
        {
            StagePlan? plan = null;

            try
            {
                plan = StagePlan.Create(frame, binding, layout, sourceColumns, cancellationToken);

                return await ReadCoreAsync(
                        frame,
                        binding,
                        table,
                        layout,
                        sourceColumns,
                        plan,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(Release(frame, table, plan, null, primary));

                throw;
            }
        }

        // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
        // async helper would allocate that helper's state machine on every suspending call.
        private static async ValueTask<StageDomains> ReadCoreAsync(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphObservedTable table,
            GraphObservedRelationLayout layout,
            ProtectedColumns source,
            StagePlan plan,
            CancellationToken cancellationToken
        )
        {
            Column[]? actual = null;

            try
            {
                RequireStage(
                    frame,
                    binding,
                    table,
                    layout,
                    source,
                    plan,
                    cancellationToken);

                using var observation = frame.BeginNativeScalarObservation(cancellationToken);
                var reader = new MySqlGraphNativeMetadataReader(frame);
                var shown = await ReadStageColumnsAsync(reader, table, plan, cancellationToken)
                    .ConfigureAwait(false);

                RequireStage(
                    frame,
                    binding,
                    table,
                    layout,
                    source,
                    plan,
                    cancellationToken);

                observation.RequireScalarCurrent(frame, cancellationToken);
                actual = new Column[layout.Fields.Count];

                for (var index = 0; index < actual.Length; index++)
                {
                    frame.Execution.AcquireTransition();
                    var original = plan.Sources[index];
                    var column = shown[index + 2];
                    var finite = IsFinite(original);
                    var observed = ObservedStage(original, column, finite);

                    if (finite)
                    {
                        var values = await ReadStageFiniteAsync(
                                reader,
                                table,
                                column.Name,
                                observed,
                                frame,
                                cancellationToken)
                            .ConfigureAwait(false);

                        observed = WithFinite(observed, values);
                        actual[index] = observed;
                        RequireSameFinite(original, observed);
                    }

                    actual[index] = observed;
                    observation.RequireScalarCurrent(frame, cancellationToken);
                    RequireStage(
                        frame,
                        binding,
                        table,
                        layout,
                        source,
                        plan,
                        cancellationToken);
                }

                await ReadStageIndexesAsync(reader, table, plan, cancellationToken)
                    .ConfigureAwait(false);

                observation.RequireScalarCurrent(frame, cancellationToken);
                RequireStage(
                    frame,
                    binding,
                    table,
                    layout,
                    source,
                    plan,
                    cancellationToken);

                return new StageDomains(
                    frame,
                    binding,
                    table,
                    layout,
                    source,
                    plan,
                    actual);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(Release(frame, table, plan, actual, primary));

                throw;
            }
        }

        /// <summary>
        /// Requires the staged field to keep its protected source domain; returns its observed image.
        /// </summary>
        private static Column ObservedStage(
            Column original,
            ShownColumn column,

            // WHY: Only a finite staging domain may differ from the protected original column type.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
            bool finite
        )
        {
            if (column.Nullable != original.Nullable
                || !StringComparer.OrdinalIgnoreCase.Equals(column.Collation, original.Collation)
                || (!finite && !StringComparer.OrdinalIgnoreCase.Equals(column.Type, original.ColumnType)))
            {
                throw Unsupported("An actual staging field differs from its protected original native domain.");
            }

            return original with
            {
                ColumnType = column.Type,
                Nullable = column.Nullable,
                Collation = column.Collation,
                FiniteMembers = null,
                NativeFiniteMemberHex = null,
            };
        }

        private static Column WithFinite(
            Column observed,
            (string[] Members, NativeFiniteHex? NativeHex) values
        )
        {
            try
            {
                return observed with
                {
                    FiniteMembers = Array.AsReadOnly(values.Members),
                    NativeFiniteMemberHex = values.NativeHex,
                };
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(values.NativeHex?.Release(primary) ?? primary);

                throw;
            }
        }

        private static void RequireSameFinite(
            Column original,
            Column observed
        )
        {
            if (!SameCopiedDomain(original, observed)
                || !original.NativeFiniteMemberHex!.SequenceEqual(observed.NativeFiniteMemberHex!))
            {
                throw Unsupported(
                    "The actual staged finite members differ from their complete native source bytes.");
            }
        }

        /// <summary>Requires this exact native image and its borrowed source lifetime on the original frame.</summary>
        internal void RequireCurrent(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphObservedTable table,
            GraphObservedRelationLayout layout
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!ReferenceEquals(frame, _frame)
                || !ReferenceEquals(binding, _binding)
                || !ReferenceEquals(table, Table)
                || !ReferenceEquals(layout, _layout))
            {
                throw Invariant("The staged native domains belong to another actual frame, table or layout.");
            }

            if (_preparation is { } preparation)
            {
                preparation.RequireCurrent(frame, binding, table.RequireInstalled(frame, binding));
            }
            else
            {
                RequireStage(
                    frame,
                    binding,
                    table,
                    layout,
                    _source,
                    _plan ?? throw Invariant("The temporary stage lost its actual native image."),
                    CancellationToken.None);
            }
        }

        /// <summary>Returns the actual staged column for one exact original and carrier field use.</summary>
        internal Column RequireField(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphObservedTable table,
            GraphObservedRelationLayout layout,
            IProperty origin,
            IProperty carrier
        )
        {
            RequireCurrent(frame, binding, table, layout);
            for (var index = 0; index < layout.Fields.Count; index++)
            {
                var field = layout.Fields[index];
                if (ReferenceEquals(field.Origin, origin)
                    && ReferenceEquals(field.Carrier, carrier))
                {
                    return _columns[index];
                }
            }

            throw Unsupported("The staging certificate did not observe this exact original and carrier field use.");
        }

        private static Exception? Release(
            MySqlGraphMutationScope frame,
            MySqlGraphObservedTable? table,
            StagePlan? plan,
            Column[]? columns,
            Exception? primary
        )
        {
            primary = ReleaseFiniteStorage(columns, primary);
            if (columns is not null)
            {
                Array.Clear(columns);
            }

            var cleanup = GraphReadCleanup.Capture(table, null);
            if (cleanup is not null)
            {
                primary = MySqlGraphMutationCleanup.Append(frame.Boundary, primary, cleanup);
            }

            return plan?.Release(primary) ?? primary;
        }

        private static void RequireStage(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphObservedTable table,
            GraphObservedRelationLayout layout,
            ProtectedColumns source,
            StagePlan plan,
            CancellationToken cancellationToken
        )
        {
            plan.RequireCurrent(frame, binding, layout, source, cancellationToken);
            table
                .RequireTemporary(frame, binding)
                .RequireColumns(frame, binding, plan.Sql);
        }
    }
}
