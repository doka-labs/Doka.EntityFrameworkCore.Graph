namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>
/// Composes current native source queries separately from cursor page transfer and ordinary snapshots.
/// </summary>
internal static partial class MySqlGraphWriterSourceQuery
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    internal sealed partial class BoundRoot
    {
        /// <summary>Composes the complete actual current locking scope for bounded native membership queries.</summary>
        /// <remarks>The caller owns bounded projections; this root never materializes Host entities.</remarks>
        internal IQueryable CurrentQuery() => BuildCurrentQuery(includePosition: false);

        /// <summary>Prepares the actual native address/column authority before a bounded composed projection.</summary>
        internal async ValueTask<IQueryable> PrepareCurrentQueryAsync(
            CancellationToken cancellationToken
        )
        {
            await EnsureLocatorAsync(cancellationToken)
                .ConfigureAwait(false);

            return CurrentQuery();
        }

        /// <summary>Borrows complete physical-key SQL from this same genuinely scoped current read.</summary>
        internal string CurrentLocatorSql(
            MySqlGraphSession session,
            GraphSourceDescriptor source,
            IReadOnlyList<IProperty> locator,
            List<MySqlGraphParameter> parameters
        )
        {
            RequireQueryEnvelope();

            if (!ReferenceEquals(session.MutationOwner, _frame)
                || !ReferenceEquals(source, _source)
                || !_locator.SequenceEqual(locator))
            {
                throw Invariant("A current physical-key cursor lost its actual source, scope or complete locator.");
            }

            return Sql(parameters, includePosition: false, nativeProperties: _locator, indexed: false);
        }

        internal bool IsSource(
            GraphSourceDescriptor source
        ) => ReferenceEquals(_source, source);

        private void RequireQueryEnvelope()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _owner?.ValidateSourceOperand(_frame);
            _sourceRead?.ValidateCurrent(_frame, _source);
            _canonical?.ValidateCurrent(_frame, _source);
            _hostRange?.ValidateCurrent(_frame, _source);
            _dependency.RequireCurrent(_frame, _definition);
            _features?.RequireCurrent(_frame, _owner!.Binding, _source, _graphKey);
            _inputs?.RequireCurrent(_frame, _definition);
            RequireSourceBasis();
            _frame.Validate(_frame.Execution.CancellationToken);
        }

        private IQueryable BuildCurrentQuery(
            bool includePosition
        )
        {
            RequireQueryEnvelope();
            List<MySqlGraphParameter> parameters = [];
            var sql = Sql(parameters, includePosition);
            var native = MySqlGraphSourceQuery.SqlRoot(
                _frame.Lease.Context,
                _source.Metadata,
                sql,
                MySqlGraphSourceQuery.NativeParameters(_frame.Lease, parameters));

            // WHY: Mapped scope/address operands belong to their original native acquisition.
            // Reapplying the model GraphKey would invoke its Host converter again on each page.
            var current = MySqlGraphSourceQuery.LiteralScope(native, _source, _graphKey);

            if (_canonical is null)
            {
                current = MySqlGraphSourceQuery.SourceFilters(current, _source);
            }

            if (_participation is not null)
            {
                current = _dependency.ObservedInputs is { } observed
                    ? MySqlGraphObservedQueryPlan.Filter(current, _participation, observed, source: _source)
                    : MySqlGraphSourceQuery.Where(current, _participation);
            }

            return _owner?.Initialization is { } initialization
                ? initialization.Query(current)
                : current;
        }

        private StringBuilder SelectCarrierSql(
            IReadOnlyList<GraphWorksetDescriptor.AddressField> fields
        )
        {
            var helper = _frame.Lease.Context.GetService<ISqlGenerationHelper>();
            var columns = fields
                .Select(field => $$"""
                    {{_table.Column(field.Origin, "p")}} AS {{
                        helper.DelimitIdentifier(field.Carrier.Name)
                    }}
                    """)
                .Distinct(StringComparer.Ordinal);

            return AppendFromSql(new StringBuilder("SELECT ").AppendJoin(", ", columns), _table, null);
        }

        private string Sql(
            List<MySqlGraphParameter> parameters,
            bool includePosition,
            IReadOnlyList<GraphWorksetDescriptor.AddressField>? carriers = null,
            IReadOnlyList<IProperty>? nativeProperties = null,
            bool indexed = true,
            int? carrierLimit = null
        )
        {
            _scopePrefix ??= _owner?.TryRequireSourceScope(_source);
            var actual = _pointPrefix ?? _scopePrefix;

            if ((_address.Length != 0 && _pointPrefix is null && (_scopePrefix is null || !_scopeAddressPrepared))
                || (actual is null && _source.GraphKey?.Properties.Count > 0))
            {
                throw Invariant("The current source has no exact native scoped or addressed acquisition.");
            }

            var selected = carriers is null
                ? SelectSql(_table, nativeProperties ?? _physicalProperties)
                : SelectCarrierSql(carriers);

            var sql = new StringBuilder(
                indexed
                    ? MySqlGraphSourceQuery.SqlRootLiteral(selected.ToString())
                    : selected.ToString()).Append(" WHERE (");

            var scope = true switch
            {
                _ when actual is null => "1 = 1",
                _ when indexed => actual.MatchSqlRoot(_frame, _table, parameters, "p"),
                _ => actual.Match(_frame, _table, parameters, "p"),
            };

            sql
                .Append(scope)
                .Append(')');

            if (_pointPrefix is null && _scopeAddressPrepared)
            {
                AppendScopedAddress(sql, parameters, indexed);
            }

            AppendNativeInputs(sql, parameters, indexed);

            var intrinsic = indexed
                ? MySqlGraphSourceQuery.IntrinsicPresenceSqlRoot(_table, "p")
                : MySqlGraphSourceQuery.IntrinsicPresenceSql(_table, "p");

            if (intrinsic is { } presence)
            {
                sql
                    .Append(" AND (")
                    .Append(presence)
                    .Append(')');
            }

            if (includePosition && _after is not null)
            {
                _after.RequireCurrent(_frame, _source, _locator);
                sql
                    .Append(" AND ")
                    .Append(
                        indexed
                            ? AfterSqlRoot(_locator, _after, Column, parameters)
                            : AfterSql(_locator, _after, Column, parameters));
            }

            if (carrierLimit is { } maximum)
            {
                // WHY: A locking derived table can materialize the whole range before an outer
                // Take(1). Bound it in the same complete native locator order as the outer cursor.
                var order = string.Join(", ", _locator.Select(Column));
                sql
                    .Append(" ORDER BY ")
                    .Append(MySqlGraphSourceQuery.SqlRootLiteral(order))
                    .Append(" LIMIT ")
                    .Append(maximum.ToString(CultureInfo.InvariantCulture));
            }

            sql.Append(
                _locking is MySqlGraphWriterLock.Update
                    ? " FOR UPDATE"
                    : " LOCK IN SHARE MODE");

            return sql.ToString();

            string Column(
                IProperty property
            ) => _table.LocatorColumn(property, "p");
        }

        /// <summary>Restricts the range to the current input row when the query has one.</summary>
        private void AppendNativeInputs(
            StringBuilder sql,
            List<MySqlGraphParameter> parameters,
            bool indexed
        )
        {
            if (_inputs is not { } inputs)
            {
                return;
            }

            inputs.RequireCurrent(_frame, _definition);
            var uses = _inputUses ?? throw Invariant("The current input row lost its captured native uses.");
            sql
                .Append(" AND ")
                .Append(
                    indexed
                        ? MySqlGraphSourceQuery.NativeInputSqlRootPredicate(_table, "p", inputs, uses, parameters)
                        : MySqlGraphSourceQuery.NativeInputPredicate(_table, "p", inputs, uses, parameters));
        }

        /// <summary>Renders existing prepared address coordinates without changing native parameter order.</summary>
        private void AppendScopedAddress(
            StringBuilder sql,
            List<MySqlGraphParameter> parameters,
            bool indexed
        )
        {
            for (var index = 0; index < _address.Length; index++)
            {
                var property = _address[index];
                var column = _table.Column(property, "p");
                sql
                    .Append(" AND (")
                    .Append(
                        indexed
                            ? MySqlGraphSourceQuery.SqlRootLiteral(column)
                            : column);

                if (_values[index] is null)
                {
                    sql.Append(" IS NULL)");
                }
                else
                {
                    var ordinal = parameters.Count.ToString(CultureInfo.InvariantCulture);
                    var name = "guard" + ordinal;
                    parameters.Add(
                        new MySqlGraphParameter(name, property.GetRelationalTypeMapping(), _values[index], false));

                    sql
                        .Append(" = ")
                        .Append(
                            indexed
                                ? $$"""{{{ordinal}}}"""
                                : $$"""@{{name}}""")
                        .Append(')');
                }
            }
        }

        /// <summary>Borrows an actual ready current cursor or native page without a new protection receipt.</summary>
        internal sealed class CurrentView
        {
            private readonly MySqlGraphWriteProtection.CurrentPage? _page;
            private readonly BoundRoot _root;

            private CurrentView(
                BoundRoot root
            )
            {
                _root = root;
            }

            private CurrentView(
                MySqlGraphWriteProtection.CurrentPage page
            )
            {
                _root = page.Root;
                _page = page;
            }

            internal MySqlGraphMutationScope Frame => _root._frame;
            internal GraphModelDescriptor Definition => _root._definition;
            internal GraphSourceDescriptor Source => _root._source;

            internal IQueryable Query
            {
                get
                {
                    RequireCurrent();

                    return _page is { } page
                        ? page.NativeRelation.Query
                        : _root.BuildCurrentQuery(includePosition: true);
                }
            }

            internal MySqlGraphNativeReadDependency Dependency
            {
                get
                {
                    RequireCurrent();

                    return _page is { } page
                        ? MySqlGraphNativeReadDependency.FromPoints(page.NativeRelation)
                        : _root.Dependency;
                }
            }

            internal MySqlGraphNativeColumnFacts.ProtectedColumns? SourceColumns
            {
                get
                {
                    RequireCurrent();

                    return _root.SourceColumns;
                }
            }

            internal MySqlGraphWriterLock Locking
            {
                get
                {
                    RequireCurrent();

                    return _root._locking;
                }
            }

            internal static CurrentView ForCursor(
                BoundRoot root
            )
            {
                var view = new CurrentView(root);
                view.RequireCurrent();

                return view;
            }

            internal static CurrentView ForPage(
                MySqlGraphWriteProtection.CurrentPage page
            )
            {
                var view = new CurrentView(page);
                view.RequireCurrent();

                return view;
            }

            /// <summary>Proves the current carrier already contains the complete membership predicate.</summary>
            internal bool CoversMembership()
            {
                RequireCurrent();

                // WHY: Only a closed, unfiltered physical range has identical carrier and entity
                // membership. A page, literal, participation predicate or converter needs the full join.
                return _page is null
                    && _root is
                    {
                        _owner.Initialization: null, _scopePrefix: not null, _sourceRead: null,
                        _participation: null, _inputs: null, _features: null, _canonical: null, _hostRange: null,
                    }
                    && Source.GraphKey?.Components.All(component => component.Literal is null) is true
                    && Source.Metadata.FindPrimaryKey() is { } primary
                    && _root._locator.SequenceEqual(primary.Properties)
                    && _root._locator.All(IsPlainLocator)
                    && MySqlGraphIdentityFacts.IsPlainHostSource(Source);
            }

            private static bool IsPlainLocator(
                IProperty property
            ) => !property.IsNullable
                && (property.ClrType == typeof(string)
                    || property.ClrType == typeof(int)
                    || property.ClrType == typeof(long))
                && property.GetRelationalTypeMapping()
                    .Converter is null;

            /// <summary>Formats the original source's fixed native carriers and captured current predicates.</summary>
            internal string CarrierSql(
                List<MySqlGraphParameter> parameters,
                IReadOnlyList<GraphWorksetDescriptor.AddressField>? selected = null,
                int? maximum = null
            )
            {
                RequireCurrent();
                var fields = selected ?? GraphWorksetDescriptor.AddressFields(Definition, Source);

                if (selected is not null
                    && fields.Any(field => !_root._rawProperties.Contains(field.Origin)))
                {
                    throw Invariant("A current native carrier requires its actual selected source field.");
                }

                return _root.Sql(parameters, includePosition: _page is null, carriers: fields, carrierLimit: maximum);
            }

            /// <summary>Formats only an actual observed target's source fields for a named native copy.</summary>
            internal string CopySourceSql(
                MySqlGraphObservedRelation.CopyTarget target,
                List<MySqlGraphParameter> parameters
            )
            {
                RequireCurrent();
                var page = _page ?? throw Invariant("A native observed copy requires an actual current page.");
                var binding = page.Owner.Protection.Binding;
                page.RequireCanonicalPurpose(target.Purpose);
                target.RequireCurrent(Frame, binding, page);
                var properties = target
                    .Fields
                    .Select(field => field.Origin)
                    .ToArray();

                if (properties.Length == 0
                    || properties.Any(property => !_root._physicalProperties.Contains(property)))
                {
                    throw Invariant("An observed copy requires the actual source's selected native columns.");
                }

                return _root.Sql(parameters, includePosition: false, nativeProperties: properties, indexed: false);
            }

            internal void RequireCurrent(

                // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
                // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
                MySqlGraphMutationScope frame,

                // WHY: The definition is only checked against the current view's own graph definition.
                // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
                GraphModelDescriptor definition,

                // WHY: The source is only checked against the current view's own source.
                // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
                GraphSourceDescriptor source
            )
            {
                if (!ReferenceEquals(frame, Frame)
                    || !ReferenceEquals(definition, Definition)
                    || !ReferenceEquals(source, Source))
                {
                    throw Invariant("The current view belongs to another actual frame, graph definition or source.");
                }

                RequireCurrent();
            }

            internal void RequireCurrent()
            {
                _root.RequireQueryEnvelope();
                var locator = _root._sourceLocator
                    ?? throw Invariant("A current view requires its actual complete native locator acquisition.");

                locator.RequireCurrent(Frame, _root._table);
                _root._scopePrefix?.RequireCurrent(Frame, _root._table);
                _root._pointPrefix?.RequireCurrent(Frame, _root._table);

                if ((_root._address.Length != 0
                        && _root._pointPrefix is null
                        && (_root._scopePrefix is null || !_root._scopeAddressPrepared))
                    || (_root._scopePrefix is null
                        && _root._pointPrefix is null
                        && Source.GraphKey?.Properties.Count > 0))
                {
                    throw Invariant("The current view lost its exact native scoped or addressed acquisition.");
                }

                if (_page is { } page)
                {
                    page.RequireRow(page.Owner, page[0]);
                    page.NativePage.RequireCurrent(Frame, Source);
                }
            }
        }
    }
}
