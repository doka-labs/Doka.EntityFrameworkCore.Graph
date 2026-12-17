namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalDbMutationStore
{
    private readonly Dictionary<IEntityType, HashSet<IProperty>> _databaseImageColumns =
        new(ReferenceEqualityComparer.Instance);

    private readonly List<DatabaseImage> _databaseImages = [];
    private bool _databaseImageMode;
    private bool _databaseImagesReady;

    /// <inheritdoc />
    internal override Task RegisterDatabaseImageColumnsAsync(
        IEntityType metadata,
        IReadOnlyList<IProperty> properties,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        _ = GraphRelationalMutationPhysicalSources.Get(Binding.Descriptor, metadata);
        var table = Table(GraphRelationalMutationPhysicalSources.Get(Binding.Descriptor, metadata));

        if (properties.Any(property => !table.Properties.Contains(property)))
        {
            throw Invariant("An image envelope contains a field outside its authorized actual native table.");
        }

        if (_owner is { _databaseImageMode: true, _databaseImagesReady: true }
            && properties.All(property => _owner._databaseImages.Any(image => image.View.Table(image.Scope.Source)
                    .Store
                == table.Store
                && image.Properties.Any(captured
                    => captured.GetColumnName(table.Store) == property.GetColumnName(table.Store)))))
        {
            return Task.CompletedTask;
        }

        if (!_owner._databaseImageColumns.TryGetValue(metadata, out var selected))
        {
            selected = [];
            _owner._databaseImageColumns.Add(metadata, selected);
        }

        if (properties.All(selected.Contains))
        {
            return Task.CompletedTask;
        }

        if (_boundary.MarkerCreationAttempted
            || _boundary.EffectsMayHaveDispatched)
        {
            throw Invariant("A database image column envelope cannot widen after the effect boundary.");
        }

        selected.UnionWith(properties);
        _owner._databaseImagesReady = false;

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    internal override async Task PrepareDatabaseBeforeImagesAsync(
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);

        if (!ReferenceEquals(_owner, this))
        {
            await _owner
                .PrepareDatabaseBeforeImagesAsync(cancellationToken)
                .ConfigureAwait(false);

            return;
        }

        if (_databaseImageMode && _databaseImagesReady)
        {
            return;
        }

        if (_boundary.MarkerCreationAttempted
            || _boundary.EffectsMayHaveDispatched)
        {
            throw Invariant("Broad rollback images must be completely captured before any possible graph effect.");
        }

        // WHY: Native copies retain arbitrary relation sizes without a client journal that grows
        // with every changed row. Their creation precedes the effect savepoint so rollback preserves them.
        _databaseImageMode = true;
        await DropDatabaseImagesAsync(cancellationToken)
            .ConfigureAwait(false);

        // WHY: Protect indexed Host views sequentially before capturing their database-image scopes.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var viewIndex = 0; viewIndex < _hostViews.Count; viewIndex++)
        {
            var view = _hostViews[viewIndex];
            await _dialect
                .ProtectDatabaseImagesAsync(
                    Lease,
                    view.Binding.Descriptor,
                    view.GraphKey,
                    cancellationToken,
                    view._nativeDomains)
                .ConfigureAwait(false);

            foreach (var scope in view.DatabaseImageScopes())
            {
                var image = await view
                    .CreateDatabaseImageAsync(scope, cancellationToken)
                    .ConfigureAwait(false);

                await view
                    .FillDatabaseImageAsync(image, image.Before, cleanup: false, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        // WHY: Earlier point captures are safe to release only after the entire native reference
        // relation exists. No graph effect can precede this mode transition.
        ClearPointImages();
        _databaseImagesReady = true;
    }

    /// <inheritdoc />
    internal override async Task<bool> TryProtectSavedChangesAsync(
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        await _dialect
            .ProtectDatabaseImagesAsync(Lease, Binding.Descriptor, GraphKey, cancellationToken, _nativeDomains)
            .ConfigureAwait(false);

        var tables = Binding
            .Descriptor
            .Sources
            .Where(source => source.Kind is GraphSourceKind.Instance
                or GraphSourceKind.Node
                or GraphSourceKind.HostNode
                or GraphSourceKind.Edge)
            .OrderBy(source => source.Kind is GraphSourceKind.Edge)
            .Select(Table)
            .DistinctBy(table => table.Store)
            .ToArray();

        var command = Lease.CreateCommand(string.Empty, cancellationToken);
        await using var commandDisposal = command.ConfigureAwait(false);
        command.CommandText = _dialect.DerivedWriteCheckSql(command, tables);
        var value = await command
            .ExecuteScalarAsync(cancellationToken)
            .ConfigureAwait(false);

        Validate(cancellationToken);

        return value is not null and not DBNull && Convert.ToInt64(value, CultureInfo.InvariantCulture) == 1;
    }

    /// <summary>Exposes only the exact protected source image captured before this group's callback.</summary>
    internal string BeforeSource(
        GraphSourceDescriptor source
    )
    {
        if (!_owner._databaseImagesReady
            || _boundary.EffectsMayHaveDispatched)
        {
            throw Invariant("A delta requires its protected initial image before any group effect.");
        }

        var image = _owner._databaseImages.Single(candidate
            => ReferenceEquals(candidate.View, this) && ReferenceEquals(candidate.Scope.Source, source));

        var table = Table(source);
        var sql = Binding.Context.GetService<ISqlGenerationHelper>();

        // WHY: A physical image is already scoped and stores native types and collations under
        // private column names. Restore mapped aliases without copying or publishing payload rows.
        var aliases = image.Properties.Select((property, index)
            => $"{image.Columns[index]} AS {sql.DelimitIdentifier(property.GetColumnName(table.Store)!)}");

        return $"(SELECT {string.Join(", ", aliases)} FROM {image.Before})";
    }

    /// <summary>
    /// Selects one property per physical column for every fact, locator, creation and generated value.
    /// </summary>
    private IProperty[] ImageProperties(
        DatabaseImageScope scope,
        GraphRelationalMutationTable table
    )
    {
        var selected = new HashSet<IProperty>(
            GraphModelFactSelection
                .SelectedProperties(Binding.Descriptor)
                .OfType<IProperty>()
                .Where(table.Properties.Contains));

        selected.UnionWith(table.Locator);
        selected.UnionWith(
            Binding
                .Descriptor
                .Sources
                .SelectMany(source => source.CreationProperties)
                .Select(creation => creation.Property.Metadata)
                .Where(table.Properties.Contains));

        selected.UnionWith(table.Properties.Where(property => property.ValueGenerated is not ValueGenerated.Never));

        if (Binding.Descriptor.Sources.All(source => !ReferenceEquals(source.Metadata, scope.Source.Metadata)))
        {
            selected.UnionWith(GraphRelationalMutationSelection.Snapshot(Binding.Descriptor, scope.Source.Metadata));
        }

        if (_owner._databaseImageColumns.TryGetValue(scope.Source.Metadata, out var extra))
        {
            selected.UnionWith(extra);
        }

        return table
            .Properties
            .Where(selected.Contains)
            .GroupBy(property => property.GetColumnName(table.Store), StringComparer.Ordinal)
            .Select(group => group.First())
            .ToArray();
    }

    private static string LocatorColumns(
        GraphRelationalMutationTable table,
        IProperty[] properties,
        string[] columns
    ) => string.Join(
        ", ",
        table.Locator.Select(property => columns[Array.FindIndex(
            properties,
            selectedProperty => selectedProperty.GetColumnName(table.Store) == property.GetColumnName(table.Store))]));

    private sealed class DatabaseImage : IDisposable
    {
        private readonly GraphExecutionScope _execution;

        private readonly long _retained;

        public DatabaseImage(
            GraphRelationalDbMutationStore view,
            DatabaseImageScope scope,
            IReadOnlyList<IProperty> properties,
            IReadOnlyList<string> columns,
            string before,
            string current,
            string declarations,
            GraphExecutionScope execution
        )
        {
            _execution = execution;
            _retained = Reserve(execution, properties.Count + 3L);
            View = view;
            Scope = scope;
            Properties = properties;
            Columns = columns;
            Before = before;
            Current = current;
            Declarations = declarations;
        }

        internal GraphRelationalDbMutationStore View { get; }
        internal DatabaseImageScope Scope { get; }
        internal IReadOnlyList<IProperty> Properties { get; }
        internal IReadOnlyList<string> Columns { get; }
        internal string Before { get; }
        internal string Current { get; }
        internal string Declarations { get; }
        internal bool BeforeCreated { get; set; }
        internal bool CurrentCreated { get; set; }
        internal IQueryable? Root { get; set; }
        internal string? OwnerTable { get; set; }
        internal IReadOnlyList<IProperty>? OwnerProperties { get; set; }
        internal bool OwnerCreated { get; set; }
        public void Dispose() => _execution.Release(_retained);

        private static long Reserve(
            GraphExecutionScope execution,
            long count
        )
        {
            execution.Retain(count);

            return count;
        }
    }
}
