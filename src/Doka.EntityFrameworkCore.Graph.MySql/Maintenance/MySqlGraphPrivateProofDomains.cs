namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Owns the fresh source domains and exact comparison relations for one private proof layout.</summary>
internal sealed class MySqlGraphPrivateProofDomains : IDisposable
{
    private readonly GraphPrivateProofSchema.Binding _binding;
    private readonly GraphBinding _definition;
    private readonly MySqlGraphNativeColumnFacts.Relation?[][] _forward;
    private readonly MySqlGraphMutationScope _frame;
    private readonly MySqlGraphNativeColumnFacts.Relation?[][] _inverseForward;
    private readonly MySqlGraphNativeColumnFacts.Relation?[][] _inverseReverse;
    private readonly MySqlGraphNativeColumnFacts.ProtectedColumns _privateColumns;
    private readonly long _retained;
    private readonly MySqlGraphNativeColumnFacts.Relation?[][] _reverse;
    private readonly Dictionary<GraphSourceDescriptor, MySqlGraphNativeColumnFacts.ProtectedColumns> _sources = [];
    private bool _disposed;

    private MySqlGraphPrivateProofDomains(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        GraphPrivateProofSchema.Binding binding,
        MySqlGraphNativeColumnFacts.ProtectedColumns privateColumns,
        long retained
    )
    {
        _frame = scope.Protection.Frame;
        _definition = scope.Protection.Binding;
        _binding = binding;
        _privateColumns = privateColumns;
        _retained = retained;
        _forward = binding
            .Origins
            .Select(coordinate =>
                new MySqlGraphNativeColumnFacts.Relation?[coordinate.Uses.Count])

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        _reverse = binding
            .Origins
            .Select(coordinate =>
                new MySqlGraphNativeColumnFacts.Relation?[coordinate.Uses.Count])

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        _inverseForward = binding
            .Origins
            .Select(coordinate =>
                new MySqlGraphNativeColumnFacts.Relation?[coordinate.Uses.Count])

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        _inverseReverse = binding
            .Origins
            .Select(coordinate =>
                new MySqlGraphNativeColumnFacts.Relation?[coordinate.Uses.Count])

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    public void Dispose() => GraphReadCleanup.Throw(Release(null));

    /// <summary>Reads each actual source table once after its genuine held locator has been acquired.</summary>
    internal static async ValueTask<MySqlGraphPrivateProofDomains> OpenAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        GraphPrivateProofSchema.Binding binding,
        MySqlGraphNativeColumnFacts.ProtectedColumns privateColumns,
        CancellationToken cancellationToken
    )
    {
        var protection = scope.Protection;
        var frame = protection.Frame;
        frame.Validate(cancellationToken);
        privateColumns.RequireCurrent(frame);
        var retained = checked(1L + 4L * binding.Origins.Sum(coordinate => coordinate.Uses.Count));
        frame.Execution.Retain(retained);
        MySqlGraphPrivateProofDomains? owner = null;

        try
        {
            var opened = new MySqlGraphPrivateProofDomains(scope, binding, privateColumns, retained);
            owner = opened;
            var requests = opened.Requests(binding, !protection.Descriptor.IsMultigraph);

            // WHY: Acquire source locators and native column facts in declaration order before retaining domain
            // relations.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < protection.Descriptor.Sources.Count; sourceIndex++)
            {
                var source = protection.Descriptor.Sources[sourceIndex];

                if (!requests.TryGetValue(source, out var properties))
                {
                    continue;
                }

                await protection
                    .EnsureSourceLocatorAsync(source, cancellationToken)
                    .ConfigureAwait(false);

                using var observation = frame.BeginNativeScalarObservation(cancellationToken);
                var columns = await MySqlGraphNativeColumnFacts
                    .ReadProtectedAsync(
                        frame,
                        observation,
                        protection.Binding,
                        source,
                        protection.RequireSourceLocator(source),
                        properties.ToArray(),
                        cancellationToken)
                    .ConfigureAwait(false);

                opened.Adopt(frame, source, columns);
            }

            return opened;
        }
        catch (Exception primary)
        {
            if (owner is not null)
            {
                GraphReadCleanup.Throw(owner.Release(primary));
            }
            else
            {
                GraphReadCleanup.Throw(
                    MySqlGraphMutationCleanup.Release(
                        frame.Boundary,
                        frame.Execution,
                        retained,
                        primary));
            }

            throw;
        }
    }

    /// <summary>Groups every mapped raw address property by its actual source occurrence.</summary>
    private Dictionary<GraphSourceDescriptor, HashSet<IProperty>> Requests(
        GraphPrivateProofSchema.Binding binding,
        bool simpleGraph
    )
    {
        var requests = new Dictionary<GraphSourceDescriptor, HashSet<IProperty>>();

        for (var coordinate = 0; coordinate < binding.Origins.Count; coordinate++)
        {
            for (var use = 0; use < binding.Origins[coordinate].Uses.Count; use++)
            {
                AddRequest(requests, GraphPrivateProofSchema.Project(binding, coordinate, use, false));

                if (binding.Owner?.Kind is GraphSourceKind.Edge
                    && simpleGraph)
                {
                    AddRequest(requests, GraphPrivateProofSchema.Project(binding, coordinate, use, true));
                }
            }
        }

        return requests;
    }

    private void AddRequest(
        Dictionary<GraphSourceDescriptor, HashSet<IProperty>> requests,
        GraphPrivateProofSchema.AddressProjection projection
    )
    {
        if (projection.Property is null
            || projection.Origin is GraphPrivateProofSchema.GraphOrigin)
        {
            return;
        }

        var source = Source(projection);

        if (!requests.TryGetValue(source, out var properties))
        {
            properties = new HashSet<IProperty>(ReferenceEqualityComparer.Instance);
            requests.Add(source, properties);
        }

        properties.Add(projection.Property);
    }

    private void Adopt(
        MySqlGraphMutationScope frame,
        GraphSourceDescriptor source,
        MySqlGraphNativeColumnFacts.ProtectedColumns columns
    )
    {
        try
        {
            _sources.Add(source, columns);
        }
        catch (Exception primary)
        {
            var cleanup = GraphReadCleanup.Capture(columns, null);
            GraphReadCleanup.Throw(
                cleanup is null
                    ? primary
                    : MySqlGraphMutationCleanup.Append(frame.Boundary, primary, cleanup));

            throw;
        }
    }

    /// <summary>Requires the actual fresh domains for a mapped source occurrence in this layout.</summary>
    private MySqlGraphNativeColumnFacts.ProtectedColumns SourceColumns(
        GraphPrivateProofSchema.AddressProjection projection
    )
    {
        RequireCurrent();

        return _sources.TryGetValue(Source(projection), out var columns)
            ? columns
            : throw Invalid("The selected private use has no actual observed source domain.");
    }

    /// <summary>Creates only a canonical use relation; a literal or held graph prefix needs no row relation.</summary>
    internal MySqlGraphNativeColumnFacts.Relation? Relation(
        int coordinate,
        int use,
        bool reversed
    )
    {
        RequireCurrent();
        var projection = GraphPrivateProofSchema.Project(_binding, coordinate, use, reversed);

        if (projection.Property is null
            || projection.Origin is GraphPrivateProofSchema.GraphOrigin)
        {
            return null;
        }

        var branch = reversed
            ? _reverse
            : _forward;

        if (branch[coordinate][use] is { } actual)
        {
            actual.RequireCurrent(_frame, actual.Origin, actual.Destination);

            return actual;
        }

        var frame = _frame;
        var created = reversed
            ? MySqlGraphNativeColumnFacts.Relation.ForReversedPrivateUse(
                frame,
                _definition,
                _binding,
                coordinate,
                use,
                SourceColumns(projection),
                SourceColumns(
                    GraphPrivateProofSchema.Project(
                        _binding,
                        coordinate,
                        use,
                        false)),
                _privateColumns)
            : MySqlGraphNativeColumnFacts.Relation.ForPrivateUse(
                frame,
                _definition,
                _binding,
                coordinate,
                use,
                SourceColumns(projection),
                _privateColumns);

        branch[coordinate][use] = created;

        return created;
    }

    /// <summary>Derives only the inverse equality transport from this same exact canonical use.</summary>
    internal MySqlGraphNativeColumnFacts.Relation? Inverse(
        int coordinate,
        int use,
        bool reversed
    )
    {
        var relation = Relation(coordinate, use, reversed);

        if (relation is null)
        {
            return null;
        }

        var branch = reversed
            ? _inverseReverse
            : _inverseForward;

        return branch[coordinate][use] ??= relation.Reverse();
    }

    /// <summary>Resolves the exact declared occurrence; equal CLR types never choose a source.</summary>
    internal GraphSourceDescriptor Source(
        GraphPrivateProofSchema.AddressProjection projection
    )
    {
        var owner = _binding.Owner ?? throw Invalid("An instance private prefix has no source row occurrence.");
        var principal = true switch
        {
            _ when projection is { Origin: GraphPrivateProofSchema.ForeignKeyOrigin, Reversed: true } => projection
                .Key,
            _ when projection is
            {
                Origin: GraphPrivateProofSchema.EndpointOrigin,
                Key.BindingKind: GraphEndpointBindingKind.PrincipalJoin,
            } => projection.Key,
            _ => null,
        };

        var source = principal is null
            ? owner
            : _definition.Descriptor.Sources.Single(candidate =>
                candidate.Path == principal.PrincipalSourcePath);

        if (projection.Property is { } property
            && source
                .Metadata
                .GetProperties()
                .All(candidate => !ReferenceEquals(candidate, property)))
        {
            throw Invalid("The declared private use lost its exact original source property occurrence.");
        }

        return source;
    }

    private void RequireCurrent()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _privateColumns.RequireCurrent(_frame);

        foreach (var source in _sources.Values)
        {
            source.RequireCurrent(_frame);
        }
    }

    private Exception? Release(
        Exception? failure
    )
    {
        if (_disposed)
        {
            return failure;
        }

        _disposed = true;
        var frame = _frame;

        foreach (var branch in new[] { _inverseReverse, _inverseForward, _reverse, _forward })
        {
            foreach (var coordinate in branch)
            {
                foreach (var relation in coordinate)
                {
                    Append(relation);
                }
            }
        }

        foreach (var source in _sources.Values)
        {
            Append(source);
        }

        _sources.Clear();

        return MySqlGraphMutationCleanup.Release(frame.Boundary, frame.Execution, _retained, failure);

        void Append(
            IDisposable? resource
        )
        {
            var cleanup = GraphReadCleanup.Capture(resource, null);

            if (cleanup is not null)
            {
                failure = MySqlGraphMutationCleanup.Append(frame.Boundary, failure, cleanup);
            }
        }
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
