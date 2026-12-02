namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Reads bounded native fields from one published population using its immutable operation sequence.</summary>
internal sealed class MySqlGraphObservedCursor : IDisposable
{
    private readonly IReadOnlyList<IQueryable>? _externalRoots;
    private readonly MySqlGraphMutationScope _frame;
    private readonly MySqlGraphObservedRelation.ObservedQueryInputs _inputs;
    private readonly LambdaExpression? _participation;
    private readonly MySqlGraphObservedRelation _relation;
    private readonly IProperty[] _selected;
    private long _after;
    private bool _disposed;
    private bool _finished;
    private Page? _page;

    private MySqlGraphObservedCursor(
        MySqlGraphObservedRelation relation,
        MySqlGraphObservedRelation.ObservedQueryInputs inputs,
        IProperty[] selected,
        LambdaExpression? participation,
        IReadOnlyList<IQueryable>? externalRoots
    )
    {
        _relation = relation;
        _inputs = inputs;
        _selected = selected;
        _participation = participation;
        _externalRoots = externalRoots;
        _frame = relation.Frame;
    }

    /// <summary>
    /// Closes only this cursor's page and metadata, leaving borrowed query inputs and relation intact.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var cleanup = GraphReadCleanup.Capture(_page, null);
        _page = null;
        Array.Clear(_selected);
        GraphReadCleanup.Throw(
            MySqlGraphMutationCleanup.Release(
                _frame.Boundary,
                _frame.Execution,
                checked(1L + _selected.Length),
                cleanup));
    }

    /// <summary>Captures finite source uses while borrowing the actual relation and query dependency.</summary>
    internal static MySqlGraphObservedCursor Open(
        MySqlGraphObservedRelation relation,
        MySqlGraphObservedRelation.ObservedQueryInputs inputs,
        IReadOnlyList<IProperty> selected,
        LambdaExpression? participation = null,
        IReadOnlyList<IQueryable>? externalRoots = null
    )
    {
        inputs.RequireRelation(relation);
        var retained = checked(1L + selected.Count);
        relation.Frame.Execution.Retain(retained);

        try
        {
            var properties = selected.ToArray();

            // WHY: Open checks properties in stored order and stops at the first invalid coordinate.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var property in properties)
            {
                if (relation.Layout.Fields.All(field => !ReferenceEquals(field.Origin, property)))
                {
                    throw Invalid("The observed cursor selected a field outside its actual source layout.");
                }
            }

            return new MySqlGraphObservedCursor(relation, inputs, properties, participation, externalRoots);
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(
                MySqlGraphMutationCleanup.Release(
                    relation.Frame.Boundary,
                    relation.Frame.Execution,
                    retained,
                    primary));

            throw;
        }
    }

    /// <summary>Publishes only original native rows; the caller disposes each page before advancing.</summary>
    internal async ValueTask<Page?> ReadAsync(
        int maximum,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum);
        RequireCurrent(cancellationToken);

        if (_page is { IsDisposed: false })
        {
            throw Invalid("Dispose the previous observed native page before advancing its cursor.");
        }

        _page = null;
        await _inputs
            .ObserveAsync(cancellationToken)
            .ConfigureAwait(false);

        if (_finished || _relation.Count == 0)
        {
            _finished = true;

            return null;
        }

        using var query = MySqlGraphDirectQuery.CreateObserved(
            _relation,
            _inputs,
            _selected,
            CursorPredicate(),
            maximum,
            _externalRoots);

        MySqlGraphOrdinarySourceRead.Page? native = null;

        try
        {
            native = await MySqlGraphOrdinarySourceRead
                .OpenAsync(query, cancellationToken)
                .ConfigureAwait(false);

            native?.RequireObservedOwner(_relation);
            await _inputs
                .ObserveAsync(cancellationToken)
                .ConfigureAwait(false);

            RequireCurrent(cancellationToken);

            if (native is null)
            {
                _finished = true;

                return null;
            }

            var after = RequireSequence(native, maximum);
            _page = new Page(this, native);
            _after = after;

            return _page;
        }
        catch (Exception primary)
        {
            var cleanup = GraphReadCleanup.Capture(native, null);
            GraphReadCleanup.Throw(
                cleanup is null
                    ? primary
                    : MySqlGraphMutationCleanup.Append(_frame.Boundary, primary, cleanup));

            throw;
        }
    }

    /// <summary>Selects rows after the cursor position that still participate with the observed owner.</summary>
    private LambdaExpression CursorPredicate()
    {
        var carrier = (IEntityType)_relation.Layout.Fields[0].Carrier.DeclaringType;
        var sequence = carrier.FindProperty("Sequence")
            ?? throw Invalid("The observed carrier lost its actual operational sequence.");

        var row = Expression.Parameter(carrier.ClrType, "observedCursorRow");
        Expression predicate = Expression.GreaterThan(
            MySqlGraphProjection.Property(row, sequence),
            MySqlGraphProjection.Parameter(_after, typeof(long)));

        if (_participation is { } participation)
        {
            if (participation.Parameters.Count != 1
                || participation.Parameters[0].Type != row.Type
                || participation.ReturnType != typeof(bool))
            {
                throw Invalid("The observed cursor participation differs from its exact carrier type.");
            }

            predicate = Expression.AndAlso(predicate, MySqlGraphProjection.Apply(participation, row));
        }

        return Expression.Lambda(predicate, row);
    }

    private long RequireSequence(
        MySqlGraphOrdinarySourceRead.Page native,

        // WHY: The requested page size bounds every observed native cursor page.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
        int maximum
    )
    {
        if (native.Count is 0
            || native.Count > maximum)
        {
            throw Invalid("The observed native cursor lost its requested positive bounded page size.");
        }

        var after = _after;

        for (var index = 0; index < native.Count; index++)
        {
            _frame.Execution.AcquireTransition();
            var actual = native.StageSequence(index);

            if (actual <= after
                || actual > _relation.Count)
            {
                throw Invalid("The observed native cursor lost its exact increasing operation sequence.");
            }

            after = actual;
        }

        return after;
    }

    private void RequireCurrent(
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _frame.Validate(cancellationToken);
        _inputs.RequireRelation(_relation);
    }

    private static GraphQueryException Invalid(
        string message
    ) => new(GraphQueryFailureReason.QualificationUndetermined, message);

    /// <summary>Owns one genuine native page while borrowing the exact published population and query inputs.</summary>
    internal sealed class Page : IDisposable
    {
        private readonly MySqlGraphObservedCursor _owner;
        private MySqlGraphOrdinarySourceRead.Page? _native;

        internal Page(
            MySqlGraphObservedCursor owner,
            MySqlGraphOrdinarySourceRead.Page native
        )
        {
            _owner = owner;
            _native = native;
        }

        internal bool IsDisposed => _native is null;
        internal int Count => NativePage.Count;

        internal MySqlGraphOrdinarySourceRead.Page NativePage
        {
            get
            {
                _owner.RequireCurrent(CancellationToken.None);
                var native = _native ?? throw new ObjectDisposedException(nameof(Page));
                native.RequireCurrent(_owner._frame, _owner._relation.Layout.Source);
                native.RequireObservedOwner(_owner._relation);

                return native;
            }
        }

        public void Dispose()
        {
            var native = _native;
            _native = null;
            native?.Dispose();
        }

        internal MySqlGraphPhysicalSource.ProviderOperand ProviderOperand(
            int ordinal,
            IProperty property
        ) => NativePage.ProviderOperand(ordinal, property);
    }
}
