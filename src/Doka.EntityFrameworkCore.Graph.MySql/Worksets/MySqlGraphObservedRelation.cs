namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Owns one complete observed canonical population on the original operation's native workspace.</summary>
internal sealed class MySqlGraphObservedRelation : IAsyncDisposable
{
    private static readonly ConditionalWeakTable<Expression, QueryRoot> s_queryRoots = new();
    private readonly long _metadataRecords;
    private readonly MySqlGraphWriteProtection.MaintenanceScope _scope;
    private long _count;
    private bool _disposed;
    private MySqlGraphNativeColumnFacts.StageDomains? _domains;
    private MySqlGraphInstalledObservedClaim? _installed;
    private CopyTarget? _pending;
    private bool _published;
    private long _reservedRows;
    private MySqlGraphNativeColumnFacts.ProtectedColumns? _sourceColumns;
    private MySqlGraphTemporaryWorkspace? _workspace;
    private bool _workspaceRecords;

    private MySqlGraphObservedRelation(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        MySqlGraphWriteProtection.CanonicalPrincipalRead purpose,
        GraphObservedRelationLayout layout,
        long metadataRecords
    )
    {
        _scope = scope;
        Purpose = purpose;
        Frame = scope.Protection.Frame;
        Binding = scope.Protection.Binding;
        Layout = layout;
        OperationId = Guid.NewGuid();
        _metadataRecords = metadataRecords;
    }

    internal GraphObservedRelationLayout Layout { get; }
    private Guid OperationId { get; }
    internal GraphBinding Binding { get; }

    internal MySqlGraphMutationScope Frame { get; }

    internal MySqlGraphWriteProtection.CanonicalPrincipalRead Purpose { get; }

    /// <summary>Borrows the exact source domains kept alive through stage cleanup.</summary>
    internal MySqlGraphNativeColumnFacts.ProtectedColumns SourceColumns
    {
        get
        {
            RequireCurrent(Frame, Binding.Descriptor);

            return _sourceColumns ?? throw Invalid("The empty observed population has no copied source fields.");
        }
    }

    /// <summary>Borrows the qualified native destination, independently of its observed row population.</summary>
    internal MySqlGraphNativeColumnFacts.StageDomains Domains
    {
        get
        {
            RequireCurrent(Frame, Binding.Descriptor);

            return _domains ?? throw Invalid("The empty observed population has no physical staging destination.");
        }
    }

    /// <summary>
    /// Counts distinct observed physical principals, retaining equal canonical tuples as separate rows.
    /// </summary>
    internal long Count
    {
        get
        {
            RequireCurrent(Frame, Binding.Descriptor);

            return _count;
        }
    }

    /// <summary>
    /// Exposes only the owned operation's carrier; execution must borrow an ObservedQueryInputs owner.
    /// </summary>
    internal IQueryable Query => CreateQuery(null, []);

    /// <summary>Quiesces owned scratch before releasing source domains and operation row reservations.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _published = false;
        Exception? failure = null;

        if (_workspace is { } workspace)
        {
            try
            {
                // WHY: Required scratch release cannot inherit forward cancellation;
                // individual native commands already honor the Host timeout.
                await workspace
                    .CleanupAsync(CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (Exception primary)
            {
                failure = primary;
            }
        }

        if (_installed is { } installed)
        {
            var cleanup = await GraphReadCleanup
                .CaptureAsync(installed, null)
                .ConfigureAwait(false);

            if (cleanup is not null)
            {
                failure = MySqlGraphMutationCleanup.Append(Frame.Boundary, failure, cleanup);
            }

            _installed = null;
        }

        failure = Release(_domains, failure);
        _domains = null;
        failure = Release(_sourceColumns, failure);
        _sourceColumns = null;
        _workspace = null;
        var retained = checked(_metadataRecords
            + _reservedRows
            + (_pending is null
                ? 0
                : 1)
            + (_workspaceRecords
                ? 2
                : 0));

        _pending = null;
        _reservedRows = 0;
        _count = 0;
        GraphReadCleanup.Throw(MySqlGraphMutationCleanup.Release(Frame.Boundary, Frame.Execution, retained, failure));
    }

    /// <summary>Constrains only this actual owned population with genuine mapped native row inputs.</summary>
    internal IQueryable QueryNativeInputs(
        MySqlGraphNativeReadDependency.RowInputs inputs,
        IReadOnlyList<(int Input, IProperty Property)> uses
    )
    {
        inputs.RequireCurrent(Frame, Binding.Descriptor);

        return CreateQuery(inputs, uses);
    }

    /// <summary>Identifies an exact privately produced query root without inferring authority from SQL text.</summary>
    internal static bool TryQueryRoot(
        Expression expression,
        out QueryRoot root
    ) => s_queryRoots.TryGetValue(expression, out root!);

    /// <summary>Projects finite native input tests while retaining every physical row for aggregate counts.</summary>
    internal IQueryable QueryPlan(
        IReadOnlyList<QueryRoot> flags
    )
    {
        if (flags.Count > 2
            || flags.Any(flag => !ReferenceEquals(flag.Relation, this) || flag.Inputs is null))
        {
            throw Invalid("An observed plan requires only its exact direct and canonical native input recipes.");
        }

        return CreateQuery(null, [], flags);
    }

    private IQueryable CreateQuery(
        MySqlGraphNativeReadDependency.RowInputs? inputs,
        IReadOnlyList<(int Input, IProperty Property)> uses,
        IReadOnlyList<QueryRoot>? flags = null
    )
    {
        RequireCurrent(Frame, Binding.Descriptor);
        var sql = Binding.Context.GetService<ISqlGenerationHelper>();
        var carrier = (IEntityType)Layout.Fields[0].Carrier.DeclaringType;
        var sequence = carrier.FindProperty("Sequence")
            ?? throw Invalid("The observed relation lost its actual address sequence carrier.");

        var columns = string.Join(", ", Layout.Fields.Select(field => sql.DelimitIdentifier(field.Carrier.Name)));

        if (_domains is { } domains)
        {
            var operation = _installed?.Storage.RowOperationId ?? Layout.OperationId;
            var sequenceProperty = _installed?.Storage.RowSequence ?? Layout.Sequence;
            List<MySqlGraphParameter> parameters =
            [
                new("observedOperation", operation.GetRelationalTypeMapping(), OperationId, false),
            ];

            var matches = new string[2];

            for (var index = 0; index < matches.Length; index++)
            {
                var flag = flags is not null && index < flags.Count
                    ? flags[index]
                    : null;

                matches[index] = flag?.Inputs is { } native
                    ? MySqlGraphSourceQuery.NativeObservedInputSqlRootPredicate(this, native, flag.Uses, parameters)
                    : "1 = 1";
            }

            var projection = string.Join(
                ", ",
                matches.Select((match, index) => $$"""
                    ({{match}}) AS {{
                        sql.DelimitIdentifier("ObservedInputMatch" + index.ToString(CultureInfo.InvariantCulture))
                    }}
                    """));

            var nativeSequence = sql.DelimitIdentifier(sequenceProperty.Name);

            var selectRoot = MySqlGraphSourceQuery.SqlRootLiteral(
                $$"""
                SELECT {{nativeSequence}} AS {{sql.DelimitIdentifier(sequence.Name)}}, {{columns}}
                """);

            var projectionSql = projection;
            var fromRoot = MySqlGraphSourceQuery.SqlRootLiteral(
                $$""" FROM {{domains.Table.Address}} WHERE {{sql.DelimitIdentifier(operation.Name)}} = """);

            var scoped = $$"""
                {{selectRoot}}, {{projectionSql}}{{fromRoot}}{0}
                """;

            if (inputs is not null)
            {
                scoped += $$"""
                     AND ({{
                         MySqlGraphSourceQuery.NativeObservedInputSqlRootPredicate(
                             this,
                             inputs,
                             uses,
                             parameters)
                     }})
                    """;
            }

            return Register(
                MySqlGraphSourceQuery.SqlRoot(
                    Binding.Context,
                    carrier,
                    scoped,
                    MySqlGraphSourceQuery.NativeParameters(Frame.Lease, parameters)));
        }

        var source = new MySqlGraphMutationTable(Layout.Source.Metadata, sql);

        var identifierSql = sql.DelimitIdentifier(sequence.Name);
        var columnSql = string.Join(
            ", ",
            Layout.Fields.Select(field => $$"""
                {{
                    source.Column(field.Origin, "observedSource")
                }} AS {{sql.DelimitIdentifier(field.Carrier.Name)}}
                """));

        var addressSql = source.Address;
        var empty = $$"""
            SELECT CAST(0 AS SIGNED) AS {{identifierSql}}, {{columnSql}}, TRUE AS
             `ObservedInputMatch0`, TRUE AS `ObservedInputMatch1` FROM {{addressSql}} AS `observedSource`
             WHERE 1 = 0
            """;

        return Register(
            MySqlGraphSourceQuery.SqlRoot(
                Binding.Context,
                carrier,
                MySqlGraphSourceQuery.SqlRootLiteral(empty),
                []));

        IQueryable Register(
            IQueryable query
        )
        {
            s_queryRoots.Add(query.Expression, new QueryRoot(this, inputs, uses.ToArray()));

            return query;
        }
    }

    /// <summary>Consumes real canonical pages to EOF before publishing any staged population.</summary>
    internal static async ValueTask<MySqlGraphObservedRelation> BuildAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        MySqlGraphWriteProtection.CanonicalPrincipalRead purpose,
        int roleOrdinal,
        MySqlGraphObservedRelations owner,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(roleOrdinal);
        var protection = scope.Protection;
        var frame = protection.Frame;
        purpose.ValidateOwner(protection);
        var layout = GraphWorksetDescriptor.ObservedLayout(protection.Descriptor, purpose.Dependent, purpose.Endpoint);
        var retained = checked(1L
            + layout.Fields.Count
            + layout.PrimaryKey.Count
            + layout.PrincipalKey.Count
            + layout.CanonicalKey.Count);

        frame.Execution.Retain(retained);
        MySqlGraphObservedRelation? relation = null;
        MySqlGraphWriteProtection.CurrentSource? current = null;
        Exception? failure = null;

        try
        {
            relation = new MySqlGraphObservedRelation(scope, purpose, layout, retained);
            owner.RegisterBuilding(scope, relation);
            current = scope.OpenCanonicalPrincipal(
                purpose,
                layout
                    .PrimaryKey
                    .Select(index => layout.Fields[index].Origin)
                    .ToArray());

            while (true)
            {
                using var page = await current
                    .ReadAsync(relation.PageSize(), cancellationToken)
                    .ConfigureAwait(false);

                if (page is null)
                {
                    break;
                }

                if (relation._domains is null)
                {
                    await relation
                        .CreateStorageAsync(roleOrdinal, cancellationToken)
                        .ConfigureAwait(false);
                }

                var target = relation.BeginCopy(page, cancellationToken);
                await page
                    .CopyObservedAsync(target, cancellationToken)
                    .ConfigureAwait(false);

                target.Finish(cancellationToken);
            }

            current.RequireCanonicalCurrent();
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        var cleanup = GraphReadCleanup.Capture(current, null);

        if (cleanup is not null)
        {
            failure = MySqlGraphMutationCleanup.Append(frame.Boundary, failure, cleanup);
        }

        if (failure is null)
        {
            try
            {
                relation!.RequireBuilding();
                relation._published = true;

                return relation;
            }
            catch (Exception primary)
            {
                failure = primary;
            }
        }

        if (relation is null)
        {
            failure = MySqlGraphMutationCleanup.Release(frame.Boundary, frame.Execution, retained, failure);
        }
        else
        {
            cleanup = await GraphReadCleanup
                .CaptureAsync(relation, null)
                .ConfigureAwait(false);

            if (cleanup is not null)
            {
                failure = MySqlGraphMutationCleanup.Append(frame.Boundary, failure, cleanup);
            }
        }

        GraphReadCleanup.Throw(failure);

        throw Invalid("The observed relation did not complete its actual canonical population.");
    }

    private async ValueTask CreateStorageAsync(
        int roleOrdinal,
        CancellationToken cancellationToken
    )
    {
        var protection = _scope.Protection;
        RequireBuilding();
        await protection
            .EnsureSourceLocatorAsync(Layout.Source, cancellationToken)
            .ConfigureAwait(false);

        using (var observation = Frame.BeginNativeScalarObservation(cancellationToken))
        {
            _sourceColumns = await MySqlGraphNativeColumnFacts
                .ReadProtectedAsync(
                    Frame,
                    observation,
                    Binding,
                    Layout.Source,
                    protection.RequireSourceLocator(Layout.Source),
                    Layout
                        .Fields
                        .Select(field => field.Origin)
                        .ToArray(),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (Binding.Descriptor.Workset.IsInstalled)
        {
            var storage = Binding.Descriptor.Workset.InstalledObserved(Layout);
            _installed = await MySqlGraphInstalledObservedClaim
                .CreatePendingAsync(
                    Frame,
                    Binding,
                    storage,
                    OperationId,
                    cancellationToken)
                .ConfigureAwait(false);

            _domains = await MySqlGraphNativeColumnFacts
                .StageDomains
                .CreateInstalledAsync(
                    Frame,
                    Binding,
                    Layout,
                    _sourceColumns,
                    _installed,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            var context = await MySqlGraphWorksetContext
                .BorrowAsync(Frame, Binding, cancellationToken)
                .ConfigureAwait(false);

            Frame.Execution.Retain(2);
            _workspaceRecords = true;
            _workspace = new MySqlGraphTemporaryWorkspace(context);
            _domains = await MySqlGraphNativeColumnFacts
                .StageDomains
                .CreateTemporaryAsync(
                    Frame,
                    Binding,
                    Layout,
                    _sourceColumns,
                    _workspace,
                    "o" + roleOrdinal.ToString("X", CultureInfo.InvariantCulture),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        RequireBuilding();
    }

    private CopyTarget BeginCopy(
        MySqlGraphWriteProtection.CurrentPage page,
        CancellationToken cancellationToken
    )
    {
        RequireBuilding();
        Frame.Validate(cancellationToken);

        if (_pending is not null
            || _domains is null
            || page.Count == 0
            || !ReferenceEquals(page.Source, Layout.Source))
        {
            throw Invalid("The observed copy requires one actual nonempty canonical page and qualified target.");
        }

        var first = checked(_count + 1);
        _ = checked(_count + page.Count);
        page.RequireCanonicalPurpose(Purpose);
        Frame.Execution.Retain(checked(1L + page.Count));

        try
        {
            _pending = new CopyTarget(this, page, first);
            _reservedRows = checked(_reservedRows + page.Count);

            return _pending;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(
                MySqlGraphMutationCleanup.Release(
                    Frame.Boundary,
                    Frame.Execution,
                    checked(1L + page.Count),
                    primary));

            throw;
        }
    }

    private int PageSize() => Frame.Execution.RemainingRetainedRecords is { } remaining
        ? (int)Math.Max(
            1,
            Math.Min(
                MySqlGraphAdjacencyValidation.BatchSize,
                (remaining - 4) / checked(4L + 2L * Layout.PrimaryKey.Count)))
        : MySqlGraphAdjacencyValidation.BatchSize;

    private void RequireBuilding()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Purpose.ValidateOwner(_scope.Protection);

        if (!ReferenceEquals(Binding, Purpose.Binding)
            || !ReferenceEquals(Layout.Source, Purpose.Source))
        {
            throw Invalid("The observed relation lost its actual canonical purpose or captured binding.");
        }

        _sourceColumns?.RequireCurrent(Frame);
        _domains?.RequireCurrent(Frame, Binding, _domains.Table, Layout);
    }

    /// <summary>Requires the published immutable role, native domains and original protection lifetime.</summary>
    internal void RequireCurrent(
        MySqlGraphMutationScope frame,
        GraphModelDescriptor definition
    )
    {
        RequireBuilding();

        if (!_published
            || _pending is not null
            || !ReferenceEquals(frame, Frame)
            || !ReferenceEquals(definition, Binding.Descriptor))
        {
            throw Invalid("The observed population is unpublished or belongs to another frame or definition.");
        }
    }

    /// <summary>Rechecks the original captured header and predecessor proof without minting a new baseline.</summary>
    internal async ValueTask ObserveCapturedAsync(
        CancellationToken cancellationToken
    )
    {
        RequireCurrent(Frame, Binding.Descriptor);
        if (_scope.IsCurrentReadback)
        {
            Purpose.ValidateOwner(_scope.Protection);
        }
        else
        {
            await Purpose
                .ObserveCapturedAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        RequireCurrent(Frame, Binding.Descriptor);
    }

    private Exception? Release(
        IDisposable? owner,
        Exception? failure
    )
    {
        var cleanup = GraphReadCleanup.Capture(owner, null);

        return cleanup is null
            ? failure
            : MySqlGraphMutationCleanup.Append(Frame.Boundary, failure, cleanup);
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    /// <summary>Retains exact native root provenance and optional original row-input constraints.</summary>
    internal sealed record QueryRoot(
        MySqlGraphObservedRelation Relation,
        MySqlGraphNativeReadDependency.RowInputs? Inputs,
        IReadOnlyList<(int Input, IProperty Property)> Uses
    );

    /// <summary>Borrows exactly one observed page and one pending qualified operation-local destination.</summary>
    internal sealed class CopyTarget
    {
        private readonly MySqlGraphObservedRelation _owner;
        private int? _originalCount;

        internal CopyTarget(
            MySqlGraphObservedRelation owner,
            MySqlGraphWriteProtection.CurrentPage page,
            long first
        )
        {
            _owner = owner;
            Page = page;
            FirstSequence = first;
            PageCount = page.Count;
        }

        private MySqlGraphMutationScope Frame => _owner.Frame;
        private GraphBinding Binding => _owner.Binding;
        private MySqlGraphWriteProtection.CurrentPage Page { get; }
        internal MySqlGraphWriteProtection.CanonicalPrincipalRead Purpose => _owner.Purpose;
        private GraphObservedRelationLayout Layout => _owner.Layout;
        private GraphSourceDescriptor Source => Layout.Source;
        internal IReadOnlyList<GraphWorksetDescriptor.AddressField> Fields => Layout.Fields;
        internal MySqlGraphObservedTable Table => _owner._domains!.Table;
        internal Guid OperationId => _owner.OperationId;
        internal IProperty OperationProperty => _owner._installed?.Storage.RowOperationId ?? Layout.OperationId;
        internal IProperty SequenceProperty => _owner._installed?.Storage.RowSequence ?? Layout.Sequence;
        internal long FirstSequence { get; }
        private int PageCount { get; }

        internal void RequireCurrent(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphWriteProtection.CurrentPage page
        )
        {
            _owner.RequireBuilding();

            if (_owner._published
                || !ReferenceEquals(_owner._pending, this)
                || !ReferenceEquals(frame, Frame)
                || !ReferenceEquals(binding, Binding)
                || !ReferenceEquals(page, Page)
                || page.Count != PageCount)
            {
                throw Invalid("The observed copy target belongs to another page, role, binding or copy phase.");
            }

            Page.NativePage.RequireCurrent(frame, Source);
            Page.RequireCanonicalPurpose(Purpose);
            Table.RequireCurrent(frame, binding);
        }

        /// <summary>Records only the original native receipt, even when the forward token just expired.</summary>
        internal void Complete(
            int originalNativeCount
        )
        {
            if (_originalCount is not null
                || !ReferenceEquals(_owner._pending, this))
            {
                throw Invalid("The observed copy already has a native completion or lost its pending owner.");
            }

            _originalCount = originalNativeCount;
        }

        internal void Finish(
            CancellationToken cancellationToken
        )
        {
            RequireCurrent(Frame, Binding, Page);
            Frame.Validate(cancellationToken);

            if (_originalCount != PageCount)
            {
                throw Invalid("The observed page copy did not insert its exact genuine physical row count.");
            }

            _owner._count = checked(_owner._count + PageCount);
            _owner._pending = null;
            Frame.Execution.Release(1);
        }
    }

    /// <summary>Borrows an actual base read and finite published populations through query cleanup.</summary>
    internal sealed class ObservedQueryInputs : IDisposable
    {
        private readonly MySqlGraphNativeReadDependency _base;
        private readonly GraphBinding _binding;
        private readonly MySqlGraphDirectQuery.PointRelation? _ownerPoints;
        private readonly MySqlGraphNativeReadDependency.RowInputs? _privateInputs;
        private readonly MySqlGraphObservedRelation? _relationOnly;
        private readonly MySqlGraphObservedRelation[] _relations;
        private bool _disposed;

        private ObservedQueryInputs(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphNativeReadDependency dependency,
            MySqlGraphObservedRelation[] relations,
            MySqlGraphObservedRelation? relationOnly = null,
            MySqlGraphNativeReadDependency.RowInputs? privateInputs = null,
            MySqlGraphDirectQuery.PointRelation? ownerPoints = null
        )
        {
            Frame = frame;
            _binding = binding;
            _base = dependency;
            _relations = relations;
            _relationOnly = relationOnly;
            _privateInputs = privateInputs;
            _ownerPoints = ownerPoints;
        }

        internal MySqlGraphMutationScope Frame { get; }
        private GraphModelDescriptor Definition => _binding.Descriptor;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Array.Clear(_relations);
            Frame.Execution.Release(checked(1L + _relations.Length));
        }

        internal static ObservedQueryInputs FromOwner(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphDirectQuery.PointRelation points,
            IReadOnlyList<MySqlGraphObservedRelation> relations
        ) => Create(frame, binding, MySqlGraphNativeReadDependency.FromPoints(points), relations, ownerPoints: points);

        internal static ObservedQueryInputs FromPrivate(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphNativeReadDependency.RowInputs inputs,
            IReadOnlyList<MySqlGraphObservedRelation> relations
        ) => Create(frame, binding, inputs.Dependency, relations, inputs);

        /// <summary>Borrows a genuine published population without manufacturing an unrelated source page.</summary>
        internal static ObservedQueryInputs FromRelation(
            MySqlGraphObservedRelation relation
        )
        {
            relation.RequireCurrent(relation.Frame, relation.Binding.Descriptor);
            relation.Frame.Execution.Retain(2);

            try
            {
                return new ObservedQueryInputs(relation.Frame, relation.Binding, default, [relation], relation);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(
                    MySqlGraphMutationCleanup.Release(
                        relation.Frame.Boundary,
                        relation.Frame.Execution,
                        2,
                        primary));

                throw;
            }
        }

        private static ObservedQueryInputs Create(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphNativeReadDependency dependency,
            IReadOnlyList<MySqlGraphObservedRelation> relations,
            MySqlGraphNativeReadDependency.RowInputs? privateInputs = null,
            MySqlGraphDirectQuery.PointRelation? ownerPoints = null
        )
        {
            dependency.RequireCurrent(frame, binding.Descriptor);
            frame.Execution.Retain(checked(1L + relations.Count));

            try
            {
                var result = new ObservedQueryInputs(
                    frame,
                    binding,
                    dependency,

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    relations.ToArray(),
                    privateInputs: privateInputs,
                    ownerPoints: ownerPoints);

                result.RequireCurrent();

                return result;
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(
                    MySqlGraphMutationCleanup.Release(
                        frame.Boundary,
                        frame.Execution,
                        checked(1L + relations.Count),
                        primary));

                throw;
            }
        }

        internal void RequireCurrent()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_relationOnly is null)
            {
                _base.RequireCurrent(Frame, Definition);
            }

            foreach (var relation in _relations)
            {
                relation.RequireCurrent(Frame, Definition);

                if (!ReferenceEquals(relation.Binding, _binding))
                {
                    throw Invalid("The observed query selected another captured Host binding envelope.");
                }
            }
        }

        internal void RequireCurrent(

            // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
            // ReSharper disable ParameterOnlyUsedForPreconditionCheck.Global
            MySqlGraphMutationScope frame,
            GraphModelDescriptor definition

            // ReSharper restore ParameterOnlyUsedForPreconditionCheck.Global
        )
        {
            if (!ReferenceEquals(frame, Frame)
                || !ReferenceEquals(definition, Definition))
            {
                throw Invalid("The observed query belongs to another actual frame or graph definition.");
            }

            RequireCurrent();
        }

        internal void RequireQueryProvider(
            IQueryProvider provider
        )
        {
            RequireCurrent();

            if (_relationOnly is null)
            {
                _base.RequireQueryProvider(provider);
            }
            else if (!ReferenceEquals(
                provider,
                Frame.Lease.Context.GetService<IAsyncQueryProvider>()))
            {
                throw Invalid("The observed stage query belongs to another actual EF query provider.");
            }
        }

        /// <summary>Requires this exact published population among the captured finite query inputs.</summary>
        internal void RequireRelation(
            MySqlGraphObservedRelation relation
        )
        {
            RequireCurrent();

            if (_relations.All(candidate => !ReferenceEquals(candidate, relation)))
            {
                throw Invalid("The native query did not borrow this actual observed population.");
            }
        }

        /// <summary>
        /// Returns only the exact native row inputs captured together with these observed populations.
        /// </summary>
        internal MySqlGraphNativeReadDependency.RowInputs RequirePrivateInputs()
        {
            RequireCurrent();

            return _privateInputs
                ?? throw Invalid("The observed query did not capture native private-row comparison inputs.");
        }

        /// <summary>Requires the same actual owner page relation captured with these published populations.</summary>
        internal void RequireOwnerPoints(
            MySqlGraphDirectQuery.PointRelation points
        )
        {
            RequireCurrent();

            if (!ReferenceEquals(points, _ownerPoints))
            {
                throw Invalid("The observed scalar query selected another actual owner page relation.");
            }
        }

        /// <summary>Brackets actual query execution with the original observations of every borrowed purpose.</summary>
        internal async ValueTask ObserveAsync(
            CancellationToken cancellationToken
        )
        {
            RequireCurrent();

            for (var index = 0; index < _relations.Length; index++)
            {
                var repeated = false;

                for (var previous = 0; previous < index; previous++)
                {
                    repeated |= ReferenceEquals(_relations[previous], _relations[index]);
                }

                if (!repeated)
                {
                    await _relations[index]
                        .ObserveCapturedAsync(cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            RequireCurrent();
        }
    }
}
