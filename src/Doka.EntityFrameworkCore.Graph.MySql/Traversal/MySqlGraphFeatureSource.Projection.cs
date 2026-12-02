namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphFeatureSource
{
    /// <summary>
    /// Evaluates the selected read expressions in EF's narrow final projection for one real closed page.
    /// </summary>
    internal ValueTask<MySqlGraphRows<object?[]>> ProjectAsync(
        MySqlGraphWriteProtection.CurrentPage page,
        IReadOnlyList<GraphRoleDescriptor> roles,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var row = Expression.Parameter(page.Source.Metadata.ClrType, "featureValue");
        var width = roles.Count
            + (page.Source.Kind is GraphSourceKind.Edge
                ? 1
                : 0);

        var values = new Expression[width];

        // WHY: Role order is also the decoding layout; no Host payload or entity enters the result.
        for (var index = 0; index < roles.Count; index++)
        {
            var role = roles[index];
            var value = GraphRelationalFeatureProjection.Read(role, row);

            values[index] = value;
        }

        if (page.Source.Kind is GraphSourceKind.Edge)
        {
            values[roles.Count] = MySqlGraphOriginalIdentity.Kind(_scope.Protection.Descriptor, page.Source, row);
        }

        return ProjectScalarsAsync(page, row, values, cancellationToken);
    }

    /// <summary>Projects native scalar reads with the same typed shaping and complete page correspondence.</summary>
    /// <remarks>The final payload cell is the verified native ordinal; read indices remain unchanged.</remarks>
    internal ValueTask<MySqlGraphRows<object?[]>> ProjectScalarsAsync(
        MySqlGraphWriteProtection.CurrentPage page,
        ParameterExpression row,
        IReadOnlyList<Expression> reads,
        CancellationToken cancellationToken
    ) => ProjectScalarsCoreAsync(
        page,
        null,
        row,
        reads,
        null,
        cancellationToken);

    /// <summary>Projects this exact owner page with its actual borrowed published canonical populations.</summary>
    internal ValueTask<MySqlGraphRows<object?[]>> ProjectObservedScalarsAsync(
        MySqlGraphWriteProtection.CurrentPage page,
        ParameterExpression row,
        IReadOnlyList<Expression> reads,
        MySqlGraphObservedRelation.ObservedQueryInputs inputs,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(inputs);

        return ProjectScalarsCoreAsync(page, null, row, reads, inputs, cancellationToken);
    }

    /// <summary>Projects the shaped reads plus the native page ordinal of every protected row.</summary>
    private IQueryable<object?[]> ScalarQuery(
        IQueryable query,
        ParameterExpression row,
        IReadOnlyList<Expression> reads,
        MySqlGraphDirectQuery.PointRelation relation,
        MySqlGraphObservedRelation.ObservedQueryInputs? observedInputs
    )
    {
        if (row.Type != query.ElementType)
        {
            throw new ArgumentException("The scalar row must have the actual protected source type.", nameof(row));
        }

        var ordinal = relation.Ordinal(row);
        var shaping = new MySqlGraphSourceQuery.ScalarProjection(
            ordinal,
            _scope.Protection.Frame.Lease.Context.GetService<ITypeMappingSource>());

        var width = reads.Count;
        var values = new Expression[width + 1];

        for (var index = 0; index < reads.Count; index++)
        {
            values[index] = Expression.Convert(shaping.Shape(reads[index]), typeof(object));
        }

        // WHY: The native ordinal is consumed below and makes even a constant-only role payload
        // a fresh per-row array. EF's client-constant safety guard remains fully enabled.
        values[width] = Expression.Convert(ordinal, typeof(object));

        return observedInputs is null
            ? MySqlGraphSourceQuery.Select<object?[]>(
                query,
                Expression.Lambda(Expression.NewArrayInit(typeof(object), values), row))
            : MySqlGraphObservedQueryPlan.Project(query, row, values, ordinal, observedInputs);
    }

    private MySqlGraphRows<object?[]> PageOrdinals(
        MySqlGraphRows<object?[]>? result,

        // WHY: The protected feature page must return exactly the expected number of rows.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
        int expectedCount,
        int width,
        int? selectedOrdinal
    )
    {
        if (result is null
            || result.Count != expectedCount)
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "A protected feature page lost its complete native correspondence.");
        }

        for (var index = 0; index < result.Count; index++)
        {
            _scope.Protection.Frame.Execution.AcquireTransition();

            if (result[index][width] is not int actual
                || actual != (selectedOrdinal ?? index))
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    "A protected feature projection changed its actual native page ordinal.");
            }
        }

        return result;
    }

    private async ValueTask<MySqlGraphRows<object?[]>> ProjectScalarsCoreAsync(
        MySqlGraphWriteProtection.CurrentPage page,
        int? selectedOrdinal,
        ParameterExpression row,
        IReadOnlyList<Expression> reads,
        MySqlGraphObservedRelation.ObservedQueryInputs? observedInputs,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var protection = _scope.Protection;
        await page
            .ObserveCanonicalAsync(cancellationToken)
            .ConfigureAwait(false);

        await page
            .EnsureNativeRelationAsync(cancellationToken)
            .ConfigureAwait(false);

        var relation = page.NativeRelation;

        if (observedInputs is not null)
        {
            observedInputs.RequireCurrent(protection.Frame, protection.Descriptor);
            observedInputs.RequireOwnerPoints(relation);
            await observedInputs
                .ObserveAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        using var processing = protection.Frame.BeginNativeScalarObservation(cancellationToken);
        var query = PageQuery(page, selectedOrdinal);
        var expectedCount = selectedOrdinal.HasValue
            ? 1
            : page.Count;

        var selected = ScalarQuery(query, row, reads, relation, observedInputs);

        if (protection.Frame.Execution.RemainingRetainedRecords is { } remaining
            && remaining < (long)expectedCount + 2)
        {
            throw protection.Frame.Execution.CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
        }

        var dependency = observedInputs is null
            ? MySqlGraphNativeReadDependency.FromPoints(relation)
            : MySqlGraphNativeReadDependency.FromObservedInputs(observedInputs);

        var result = await MySqlGraphRows<object?[]>
            .ReadDependencyAsync(
                selected,
                protection.Frame.Execution,
                checked(expectedCount + 1),
                dependency,
                processing,
                cancellationToken)
            .ConfigureAwait(false);

        try
        {
            processing.RequireScalarCurrent(protection.Frame, cancellationToken);
            result = PageOrdinals(result, expectedCount, reads.Count, selectedOrdinal);

            // WHY: Finish this pending native observation before starting canonical observations;
            // owner/version-qualified disposal makes the outer using's fallback harmless.
            // ReSharper disable once DisposeOnUsingVariable
            processing.Dispose();
            await page
                .ObserveCanonicalAsync(cancellationToken)
                .ConfigureAwait(false);

            if (observedInputs is not null)
            {
                await observedInputs
                    .ObserveAsync(cancellationToken)
                    .ConfigureAwait(false);
            }

            return result;
        }
        catch (Exception primary)
        {
            var cleanup = GraphReadCleanup.Capture(result, null);
            GraphReadCleanup.Throw(
                cleanup is null
                    ? primary
                    : MySqlGraphMutationCleanup.Append(protection.Frame.Boundary, primary, cleanup));

            throw;
        }
    }

    /// <summary>Correlates a real closed page with its original complete protected native locator.</summary>
    internal IQueryable PageQuery(
        MySqlGraphWriteProtection.CurrentPage page,
        int? ordinal = null
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!ReferenceEquals(page.Owner, _scope))
        {
            throw new InvalidOperationException("The current page belongs to another maintenance acquisition.");
        }

        var query = page.NativeRelation.Query;

        if (ordinal is not { } selected)
        {
            return query;
        }

        page.RequireRow(_scope, page[selected]);
        var row = Expression.Parameter(query.ElementType, "featurePoint");

        return MySqlGraphSourceQuery.Where(
            query,
            Expression.Lambda(
                Expression.Equal(
                    page.NativeRelation.Ordinal(row),
                    Expression.Constant(selected)),
                row));
    }
}
