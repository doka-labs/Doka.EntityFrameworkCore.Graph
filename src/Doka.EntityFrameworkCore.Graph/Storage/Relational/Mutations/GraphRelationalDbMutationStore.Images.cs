namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalDbMutationStore
{
    private readonly Dictionary<IEntityType, HashSet<IProperty>> _databaseImageColumns =
        new(ReferenceEqualityComparer.Instance);

    private readonly List<DatabaseImage> _databaseImages = [];
    private bool _databaseImageMode;
    private bool _databaseImagesReady;

    /// <inheritdoc />
    internal override ValueTask RegisterDatabaseImageColumnsAsync(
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
            && properties.All(property => _owner._databaseImages.Any(image =>
                image.View.Table(image.Scope.Source)
                    .Store
                == table.Store
                && image.Properties.Any(captured =>
                    captured.GetColumnName(table.Store) == property.GetColumnName(table.Store)))))
        {
            return ValueTask.CompletedTask;
        }

        if (!_owner._databaseImageColumns.TryGetValue(metadata, out var selected))
        {
            selected = [];
            _owner._databaseImageColumns.Add(metadata, selected);
        }

        if (properties.All(selected.Contains))
        {
            return ValueTask.CompletedTask;
        }

        if (_boundary.MarkerCreationAttempted
            || _boundary.EffectsMayHaveDispatched)
        {
            throw Invariant("A database image column envelope cannot widen after the effect boundary.");
        }

        selected.UnionWith(properties);
        _owner._databaseImagesReady = false;

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    internal override async ValueTask PrepareDatabaseBeforeImagesAsync(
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

    private async ValueTask<DatabaseImage> CreateDatabaseImageAsync(
        DatabaseImageScope scope,
        CancellationToken cancellationToken
    )
    {
        var table = Table(scope.Source);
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

        var properties = table
            .Properties
            .Where(selected.Contains)
            .GroupBy(property => property.GetColumnName(table.Store), StringComparer.Ordinal)
            .Select(group => group.First())
            .ToArray();

        var sql = Binding.Context.GetService<ISqlGenerationHelper>();
        var workspace = ReadPlatform.WorkspaceDialect;
        var suffix = Guid
            .NewGuid()
            .ToString("N");

        var before = sql.DelimitIdentifier(workspace.TemporaryName("dg_before_" + suffix));
        var current = sql.DelimitIdentifier(workspace.TemporaryName("dg_current_" + suffix));
        var columns = new string[properties.Length];
        var declarations = new string[properties.Length];

        for (var index = 0; index < properties.Length; index++)
        {
            columns[index] = sql.DelimitIdentifier("c" + index.ToString(CultureInfo.InvariantCulture));
            var facts = await _session
                .CapturePhysicalCoordinateAsync(
                    Binding.Descriptor,
                    properties[index],
                    cancellationToken)
                .ConfigureAwait(false);

            declarations[index] = $$"""
                {{columns[index]}} {{_dialect.ImageColumnType(facts.Value)}}{{
                    workspace.CollationSql(facts.Value, sql)
                }} NULL
                """;
        }

        var image = new DatabaseImage(
            this,
            scope,
            properties,
            columns,
            before,
            current,
            Execution);

        _owner._databaseImages.Add(image);

        await CreateImageObjectAsync(
                workspace.CreateTemporaryTableSql(before, string.Join(", ", declarations)),
                () => image.BeforeCreated = true,
                cancellationToken)
            .ConfigureAwait(false);

        await CreateImageObjectAsync(
                workspace.CreateTemporaryTableSql(current, string.Join(", ", declarations)),
                () => image.CurrentCreated = true,
                cancellationToken)
            .ConfigureAwait(false);

        var locatorColumns = table.Locator.Select(property => columns[Array.FindIndex(
            properties,
            selectedProperty => selectedProperty.GetColumnName(table.Store) == property.GetColumnName(table.Store))]);

        var indexColumns = string.Join(", ", locatorColumns);
        await CommandAsync(
                $$"""
                CREATE INDEX {{sql.DelimitIdentifier("dg_before_pk_" + suffix)}}
                ON {{before}} ({{indexColumns}})
                """,
                cancellationToken)
            .ConfigureAwait(false);

        await CommandAsync(
                $$"""
                CREATE INDEX {{sql.DelimitIdentifier("dg_current_pk_" + suffix)}}
                ON {{current}} ({{indexColumns}})
                """,
                cancellationToken)
            .ConfigureAwait(false);

        await PrepareImageScopeAsync(image, cancellationToken)
            .ConfigureAwait(false);

        return image;
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private async ValueTask FillDatabaseImageAsync(
        DatabaseImage image,
        string destination,
        bool cleanup,
        CancellationToken cancellationToken
    )
    {
        if (image.OwnerTable is not null)
        {
            await FillOwnedDatabaseImageAsync(image, destination, cleanup, cancellationToken)
                .ConfigureAwait(false);

            return;
        }

        var root = image.Root ?? throw Invariant("A native database image omitted its prepared source query.");
        var row = Expression.Parameter(root.ElementType, "databaseImage");
        var values = Expression.NewArrayInit(
            typeof(object),
            image.Properties.Select(property =>
                Expression.Convert(GraphRelationalProjection.Property(row, property), typeof(object))));

        var projected = GraphRelationalSourceQuery.Select<object?[]>(root, Expression.Lambda(values, row));
        var command = projected.CreateDbCommand();
        await using var commandDisposal = command.ConfigureAwait(false);

        if (!ReferenceEquals(command.Connection, Lease.NativeConnection))
        {
            throw Invariant("A database image projection left its captured native connection.");
        }

        command.Transaction = Lease.NativeTransaction;
        command.CommandText = $$"""
            INSERT INTO {{destination}} ({{string.Join(", ", image.Columns)}}) {{command.CommandText}}
            """;

        if (cleanup)
        {
            Lease.ValidateWitness(cancellationToken);
        }
        else
        {
            Validate(cancellationToken);
        }

        await command
            .ExecuteNonQueryAsync(cancellationToken)
            .ConfigureAwait(false);

        Lease.ValidateWitness(cancellationToken);
    }

    private async ValueTask<bool> VerifyDatabaseImagesAsync(
        CancellationToken cleanupCancellationToken
    )
    {
        // WHY: Build native image comparisons directly from the indexed database-image inventory.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _owner._databaseImages.Count; index++)
        {
            var image = _owner._databaseImages[index];
            var view = image.View;
            var table = view.Table(image.Scope.Source);
            var original = new List<string>(image.Properties.Count + table.Locator.Count);

            // WHY: Resolve each indexed locator's image column before appending its native equality condition.
            // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
            for (var locatorIndex = 0; locatorIndex < table.Locator.Count; locatorIndex++)
            {
                var locator = table.Locator[locatorIndex];
                var imageIndex = ImagePropertyIndex(image, table, locator);
                original.Add(
                    $$"""
                    {{table.Column(locator, "live")}} = before_image.{{image.Columns[imageIndex]}}
                    """);
            }

            // WHY: Pair each image property with the stored image column at the same component position.
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var component = 0; component < image.Properties.Count; component++)
            {
                original.Add(
                    _dialect.ExactImageValueSql(
                        table.Column(image.Properties[component], "live"),
                        $$"""before_image.{{image.Columns[component]}}"""));
            }

            // WHY: The expected relation matches the raw table, not a current membership join.
            // A changed/deleted principal must not hide an original that moved out of the graph.
            var missing = $$"""
                SELECT CASE WHEN EXISTS (SELECT 1
                FROM {{image.Before}} before_image
                WHERE NOT EXISTS (SELECT 1
                FROM {{table.Address}} live
                WHERE {{string.Join(" AND ", original)}}))
                THEN 1
                ELSE 0 END
                """;

            if (await CleanupScalarTrueAsync(missing, cleanupCancellationToken)
                .ConfigureAwait(false))
            {
                return false;
            }

            await view
                .FillDatabaseImageAsync(
                    image,
                    image.Current,
                    cleanup: true,
                    cancellationToken: cleanupCancellationToken)
                .ConfigureAwait(false);

            var current = table
                .Locator
                .Select(property => image.Columns[ImagePropertyIndex(image, table, property)])
                .Select(column => $$"""current_image.{{column}} = before_image.{{column}}""")
                .Concat(
                    image.Columns.Select(column =>
                        _dialect.ExactImageValueSql(
                            $$"""current_image.{{column}}""",
                            $$"""
                            before_image.{{column}}
                            """)));

            var additional = $$"""
                SELECT CASE WHEN EXISTS (SELECT 1
                FROM {{image.Current}} current_image
                WHERE NOT EXISTS (SELECT 1
                FROM {{image.Before}} before_image
                WHERE {{string.Join(" AND ", current)}}))
                THEN 1
                ELSE 0 END
                """;

            if (await CleanupScalarTrueAsync(additional, cleanupCancellationToken)
                .ConfigureAwait(false))
            {
                return false;
            }
        }

        return true;
    }

    private async ValueTask CreateImageObjectAsync(
        string sql,
        Action created,
        CancellationToken cancellationToken
    )
    {
        var acknowledged = false;

        try
        {
            var command = Lease.CreateCommand(sql, cancellationToken);
            await using var commandDisposal = command.ConfigureAwait(false);
            await command
                .ExecuteNonQueryAsync(cancellationToken)
                .ConfigureAwait(false);

            acknowledged = true;
            created();
            Validate(cancellationToken);
        }
        catch (Exception failure) when (!acknowledged)
        {
            // WHY: A failed CREATE response does not prove whether native creation dispatched.
            // Without a successful ownership receipt, guessing DROP could remove an existing object.
            // Require whole-Host rollback, which also undoes this engine's transactional TEMP DDL.
            _boundary.RecordCleanup(
                new InvalidOperationException(
                    "Private database-image creation has no established native ownership receipt.",
                    failure));

            throw;
        }
    }

    private async ValueTask<bool> CleanupScalarTrueAsync(
        string sql,
        CancellationToken cleanupCancellationToken
    )
    {
        var command = Lease.CreateCleanupCommand(sql, cleanupCancellationToken);
        await using var commandDisposal = command.ConfigureAwait(false);
        var value = await command
            .ExecuteScalarAsync(cleanupCancellationToken)
            .ConfigureAwait(false);

        Lease.ValidateWitness(cleanupCancellationToken);

        return value is not null and not DBNull && Convert.ToInt64(value, CultureInfo.InvariantCulture) == 1;
    }

    private async ValueTask DropDatabaseImagesAsync(
        CancellationToken cleanupCancellationToken
    )
    {
        Exception? failure = null;
        _owner._databaseImagesReady = false;

        for (var index = _owner._databaseImages.Count - 1; index >= 0; index--)
        {
            var image = _owner._databaseImages[index];

            if (image.OwnerCreated)
            {
                try
                {
                    await CleanupCommandAsync(
                            ReadPlatform.WorkspaceDialect.DropTemporaryTableSql(
                                image.OwnerTable ?? throw Invariant("A created owner image lost its private name.")),
                            cleanupCancellationToken)
                        .ConfigureAwait(false);

                    image.OwnerCreated = false;
                }
                catch (Exception cleanup)
                {
                    failure = failure is null
                        ? cleanup
                        : new AggregateException(failure, cleanup);
                }
            }

            foreach (var before in new[] { false, true })
            {
                if (!(before
                    ? image.BeforeCreated
                    : image.CurrentCreated))
                {
                    continue;
                }

                try
                {
                    await CleanupCommandAsync(
                            ReadPlatform.WorkspaceDialect.DropTemporaryTableSql(
                                before
                                    ? image.Before
                                    : image.Current),
                            cleanupCancellationToken)
                        .ConfigureAwait(false);

                    if (before)
                    {
                        image.BeforeCreated = false;
                    }
                    else
                    {
                        image.CurrentCreated = false;
                    }
                }
                catch (Exception cleanup)
                {
                    failure = failure is null
                        ? cleanup
                        : new AggregateException(failure, cleanup);
                }
            }

            if (image is { BeforeCreated: false, CurrentCreated: false, OwnerCreated: false })
            {
                image.Dispose();
                _owner._databaseImages.RemoveAt(index);
            }
        }

        GraphReadCleanup.Throw(failure);
    }

    private void RequireImageColumns(
        IEntityType metadata,
        IEnumerable<IProperty>? properties
    )
    {
        var source = GraphRelationalMutationPhysicalSources.Get(Binding.Descriptor, metadata);
        var table = Table(source);
        var images = _owner._databaseImages;
        var capturedStore = false;

        // WHY: Search indexed captured images and stop when the requested physical store is found.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var index = 0; index < images.Count; index++)
        {
            if (images[index]
                    .View
                    .Table(images[index].Scope.Source)
                    .Store
                == table.Store)
            {
                capturedStore = true;

                break;
            }
        }

        if (!_owner._databaseImagesReady
            || !capturedStore)
        {
            throw Invariant("An effect is outside the complete protected native before-image envelope.");
        }

        if (properties is null)
        {
            return;
        }

        foreach (var property in properties)
        {
            var captured = false;
            var column = property.GetColumnName(table.Store);

            for (var index = 0; index < images.Count && !captured; index++)
            {
                var image = images[index];

                if (image.View.Table(image.Scope.Source)
                        .Store
                    != table.Store)
                {
                    continue;
                }

                // WHY: Inspect indexed image properties and stop at the first exact native column match.
                // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
                for (var field = 0; field < image.Properties.Count; field++)
                {
                    if (image
                            .Properties[field]
                            .GetColumnName(table.Store)
                        == column)
                    {
                        captured = true;

                        break;
                    }
                }
            }

            if (!captured)
            {
                throw Invariant("An effect requires an uncaptured native column after image-envelope closure.");
            }
        }
    }

    private static int ImagePropertyIndex(
        DatabaseImage image,
        GraphRelationalMutationTable table,
        IProperty property
    )
    {
        for (var index = 0; index < image.Properties.Count; index++)
        {
            if (image
                    .Properties[index]
                    .GetColumnName(table.Store)
                == property.GetColumnName(table.Store))
            {
                return index;
            }
        }

        throw Invariant("A native image omitted part of its complete physical locator.");
    }

    private void ClearPointImages()
    {
        // WHY: Dispose each indexed point image before releasing its charge and clearing the shared inventory.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _before.Count; index++)
        {
            _before[index]
                .Dispose();

            Execution.Release(1);
        }

        _before.Clear();
        _beforeBuckets.Clear();
        Execution.Release(_owner._beforeBucketReservations);
        _owner._beforeBucketReservations = 0;
    }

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
        }

        internal GraphRelationalDbMutationStore View { get; }
        internal DatabaseImageScope Scope { get; }
        internal IReadOnlyList<IProperty> Properties { get; }
        internal IReadOnlyList<string> Columns { get; }
        internal string Before { get; }
        internal string Current { get; }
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
