namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphRelationalDbMutationStore
{
    /// <summary>Gets the original native lease only for this captured Host-save producer.</summary>
    internal GraphRelationalSessionLease HostLease => Lease;

    internal override async Task BindHostDefinitionsAsync(
        IReadOnlyList<GraphRelationalMutationStoreBinding> bindings,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);

        if (!ReferenceEquals(_owner, this))
        {
            throw Invariant("A Host definition envelope must be captured before any marker or possible effect.");
        }

        // WHY: Validate every indexed Host binding before taking additional native protection.
        // A later validation error must not leave an implicitly widened set of admitted definitions.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < bindings.Count; index++)
        {
            ValidateHostBinding(bindings[index].Binding, bindings[index].GraphKey);
        }

        // WHY: Resolve indexed Host bindings sequentially after the complete validation pass.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < bindings.Count; index++)
        {
            var item = bindings[index];
            var existing = await FindHostViewAsync(item.Binding, item.GraphKey, cancellationToken)
                .ConfigureAwait(false);

            if (existing is not null)
            {
                continue;
            }

            if (_boundary.MarkerCreationAttempted
                || _boundary.EffectsMayHaveDispatched)
            {
                throw Invariant("A Host save cannot widen an envelope after marker creation or a possible effect.");
            }

            var view = new GraphRelationalDbMutationStore(
                item.Binding,
                item.GraphKey,
                _session,
                ReadPlatform,
                _dialect,
                _boundary,
                this);

            await _session
                .RequireReadViewAsync(
                    GraphRelationalMutationPhysicalSources
                        .All(item.Binding.Descriptor)
                        .Select(source => source.Metadata)
                        .Distinct()
                        .ToArray(),
                    cancellationToken)
                .ConfigureAwait(false);

            await view
                .ProtectDefinitionAsync(item.GraphKey, cancellationToken)
                .ConfigureAwait(false);

            _hostViews.Add(view);
            _databaseImagesReady = false;
        }
    }

    internal override async ValueTask<GraphRelationalMutationStore> ForBindingAsync(
        GraphBinding binding,
        GraphInstanceKey graphKey,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        ValidateHostBinding(binding, graphKey);
        var view = await _owner
            .FindHostViewAsync(binding, graphKey, cancellationToken)
            .ConfigureAwait(false);

        return view ?? throw Invariant("A Host save cannot widen its captured definition and graph-instance envelope.");
    }

    internal override async Task BeforeHostEffectsAsync(
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        RequireProtection();
        await EnsureMarkerAsync(cancellationToken)
            .ConfigureAwait(false);

        _boundary.BeforeEffect();
        _owner._hostEffectsStarted = true;
        _owner._hostEffectsConfirmed = false;
        _owner._hostDispatchUnverified = true;
    }

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    internal override async ValueTask<GraphRelationalMutationRow?> ReadPhysicalRowAsync(
        IEntityType metadata,
        IReadOnlyDictionary<IProperty, object?> locator,
        CancellationToken cancellationToken,
        IReadOnlyList<IProperty>? additionalProperties = null
    )
    {
        Validate(cancellationToken);
        var source = GraphRelationalMutationPhysicalSources.Get(Binding.Descriptor, metadata);
        var properties = metadata.FindPrimaryKey()
                ?.Properties
            ?? throw Invariant("A physical Host image requires its complete mapped primary key.");

        if (locator.Count != properties.Count
            || properties.Any(property => !locator.ContainsKey(property)))
        {
            throw Invariant("A physical Host image omitted or changed its complete primary locator.");
        }

        // WHY: Graph/source/global Host filters determine participation separately. A physical
        // before-image must still observe a row that this Host save withdraws from participation.
        var root = GraphRelationalSourceQuery.Root(Binding.Context, metadata);
        root = root.Provider.CreateQuery(
            Expression.Call(
                typeof(EntityFrameworkQueryableExtensions),
                nameof(EntityFrameworkQueryableExtensions.IgnoreQueryFilters),
                [metadata.ClrType],
                root.Expression));

        root = Where(root, locator);
        GraphRelationalMutationRow? found = null;

        try
        {
            await foreach (var candidate in ReadRootAsync(
                    source,
                    root,
                    cancellationToken,
                    additionalProperties,
                    maximumRows: 2)

                // WHY: ReadRootAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                if (found is not null)
                {
                    candidate.Dispose();

                    throw Invariant("A physical Host locator identified multiple stored rows.");
                }

                found = candidate;
            }

            if (!_owner._hostEffectsStarted)
            {
                await CaptureBeforeAsync(source, locator, found?.Values, cancellationToken)
                    .ConfigureAwait(false);
            }
            else if (_owner._hostEffectsConfirmed
                && found is not null)
            {
                await CaptureBeforeAsync(source, locator, null, cancellationToken)
                    .ConfigureAwait(false);
            }

            var result = found;
            found = null;

            return result;
        }
        finally
        {
            found?.Dispose();
        }
    }

    /// <summary>Checks the actual EF child frame without opening or changing its native owner.</summary>
    internal void ValidateHostFrame(
        DbContext context,
        GraphExecutionScope execution,
        IRelationalConnection connection,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);

        if (!ReferenceEquals(context, Binding.Context)
            || !ReferenceEquals(execution, Execution)
            || !ReferenceEquals(connection, Lease.Connection))
        {
            throw Invariant("A Host save child must use its captured context, execution and native connection.");
        }
    }

    /// <summary>Accepts native effect completion only from the preserving EF command observer.</summary>
    internal void ConfirmHostEffects(
        GraphRelationalHostCommandDiagnostics.Receipt receipt
    )
    {
        receipt.RequireStore(this);
        _owner._hostEffectsConfirmed = true;
        _owner._hostDispatchUnverified = false;
    }

    private void ValidateHostBinding(
        GraphBinding binding,
        GraphInstanceKey graphKey
    )
    {
        binding.ValidateReferenceAddress();

        if (!ReferenceEquals(binding.Context, Binding.Context)
            || !ReferenceEquals(binding.Context.Model, Binding.Context.Model)
            || binding.ReferenceDomain.StoreAddress != Binding.ReferenceDomain.StoreAddress
            || !StringComparer.Ordinal.Equals(binding.Descriptor.ProviderName, _dialect.ProviderName)
            || !binding.Descriptor.GraphKeyType.IsInstanceOfType(graphKey.UntypedValue))
        {
            throw Invariant("A Host save definition must share the exact captured rental, model and native store.");
        }
    }

    private async ValueTask<GraphRelationalDbMutationStore?> FindHostViewAsync(
        GraphBinding binding,
        GraphInstanceKey graphKey,
        CancellationToken cancellationToken
    )
    {
        // WHY: Search indexed Host views using native graph-key equality under the caller's cancellation token.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _hostViews.Count; index++)
        {
            var candidate = _hostViews[index];

            if (ReferenceEquals(candidate.Binding.Descriptor, binding.Descriptor)
                && await candidate
                    .GraphKeysEqualAsync(candidate.GraphKey, graphKey, cancellationToken)
                    .ConfigureAwait(false))
            {
                return candidate;
            }
        }

        return null;
    }

    private async ValueTask<bool> GraphKeysEqualAsync(
        GraphInstanceKey first,
        GraphInstanceKey second,
        CancellationToken cancellationToken
    )
    {
        if (ReferenceEquals(first, second)
            || ReferenceEquals(first.UntypedValue, second.UntypedValue)
            || Binding.ReferenceProvider.HasExactGraphKeyMatch(Binding.Descriptor, first, second))
        {
            return true;
        }

        var key = Binding
            .Descriptor
            .Sources
            .Select(source => source.GraphKey)
            .FirstOrDefault(value => value is not null);

        if (key is null)
        {
            // WHY: A fixed namespace has no physical alias domain; its published provider comparison
            // already governs reference construction. Mutable binary coordinates still compare structurally.
            return first.UntypedValue is byte[] left && second.UntypedValue is byte[] right
                ? left
                    .AsSpan()
                    .SequenceEqual(right)
                : Equals(first.UntypedValue, second.UntypedValue);
        }

        var leftValues = GraphRelationalProjection.Split(key, first);
        var rightValues = GraphRelationalProjection.Split(key, second);
        var sql = Binding.Context.GetService<ISqlGenerationHelper>();
        var command = Lease.CreateCommand(string.Empty, cancellationToken);
        await using var commandDisposal = command.ConfigureAwait(false);
        var parts = new List<string>(key.Components.Count);

        for (var index = 0; index < key.Components.Count; index++)
        {
            var component = key.Components[index];
            var mapping = component.NativeMapping
                ?? throw Invariant("A Host graph coordinate lost its native mapping.");

            var facts = await ReadSession
                .QualifyWorkspaceCoordinateAsync(
                    Binding.Descriptor,
                    component,
                    cancellationToken)
                .ConfigureAwait(false);

            var leftName = "left" + index.ToString(CultureInfo.InvariantCulture);
            var rightName = "right" + index.ToString(CultureInfo.InvariantCulture);
            command.Parameters.Add(mapping.CreateParameter(command, leftName, leftValues[index], false));
            command.Parameters.Add(mapping.CreateParameter(command, rightName, rightValues[index], false));
            var collation = ReadPlatform.WorkspaceDialect.CollationSql(facts, sql);
            parts.Add(
                $$"""
                CAST({{sql.GenerateParameterName(leftName)}} AS {{facts.ColumnType}}){{collation}} = {{
                    sql.GenerateParameterName(rightName)
                }}{{collation}}
                """);
        }

        command.CommandText = $$"""SELECT CASE WHEN {{string.Join(" AND ", parts)}} THEN 1 ELSE 0 END""";
        var result = await command
            .ExecuteScalarAsync(cancellationToken)
            .ConfigureAwait(false);

        Validate(cancellationToken);

        return result is not null and not DBNull && Convert.ToInt64(result, CultureInfo.InvariantCulture) == 1;
    }
}
