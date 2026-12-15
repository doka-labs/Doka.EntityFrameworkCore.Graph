namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphRelationalDbMutationStore
{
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
            var missing = MissingOriginalsSql(image, table);

            if (await CleanupScalarTrueAsync(missing, cleanupCancellationToken)
                .ConfigureAwait(false))
            {
                return false;
            }

            // WHY: Only rollback verification reads a second image. Its anti-join scans this side
            // once and seeks the indexed before-image. Preserve the original native declarations
            // and the ownership receipt even if the cleanup command is interrupted after CREATE.
            await view
                .CreateImageObjectAsync(
                    view.ReadPlatform.WorkspaceDialect.CreateTemporaryTableSql(image.Current, image.Declarations),
                    () => image.CurrentCreated = true,
                    cleanupCancellationToken,
                    cleanup: true)
                .ConfigureAwait(false);

            await view
                .FillDatabaseImageAsync(
                    image,
                    image.Current,
                    cleanup: true,
                    cancellationToken: cleanupCancellationToken)
                .ConfigureAwait(false);

            var additional = AdditionalCurrentSql(image, table);

            if (await CleanupScalarTrueAsync(additional, cleanupCancellationToken)
                .ConfigureAwait(false))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Asks whether a before-image row has no live row with the same locator and values.</summary>
    private string MissingOriginalsSql(
        DatabaseImage image,
        GraphRelationalMutationTable table
    )
    {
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
        return $$"""
            SELECT CASE WHEN EXISTS (SELECT 1
            FROM {{image.Before}} before_image
            WHERE NOT EXISTS (SELECT 1
            FROM {{table.Address}} live
            WHERE {{string.Join(" AND ", original)}}))
            THEN 1
            ELSE 0 END
            """;
    }

    /// <summary>Asks whether the rollback image holds a row that the before-image does not.</summary>
    private string AdditionalCurrentSql(
        DatabaseImage image,
        GraphRelationalMutationTable table
    )
    {
        var current = table
            .Locator
            .Select(property => image.Columns[ImagePropertyIndex(image, table, property)])
            .Select(column => $$"""current_image.{{column}} = before_image.{{column}}""")
            .Concat(
                image.Columns.Select(column => _dialect.ExactImageValueSql(
                    $$"""current_image.{{column}}""",
                    $$"""
                    before_image.{{column}}
                    """)));

        return $$"""
            SELECT CASE WHEN EXISTS (SELECT 1
            FROM {{image.Current}} current_image
            WHERE NOT EXISTS (SELECT 1
            FROM {{image.Before}} before_image
            WHERE {{string.Join(" AND ", current)}}))
            THEN 1
            ELSE 0 END
            """;
    }

    private async Task DropDatabaseImagesAsync(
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
}
