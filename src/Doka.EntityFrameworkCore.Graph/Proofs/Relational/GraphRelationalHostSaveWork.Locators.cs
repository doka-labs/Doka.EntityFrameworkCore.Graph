namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphRelationalHostSaveWork
{
    private static async ValueTask<GraphRelationalMutationRow?> LogicalAsync(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?> locator,
        CancellationToken cancellationToken
    )
    {
        GraphRelationalMutationRow? result = null;

        try
        {
            await foreach (var row in store
                .ReadRowsAsync(
                    source,
                    null,
                    null,
                    locator,
                    cancellationToken,
                    maximumRows: 2)

                // WHY: ReadRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                if (result is not null)
                {
                    row.Dispose();

                    throw Invalid("A captured Host physical point has ambiguous logical source participation.");
                }

                result = row;
            }

            return result;
        }
        catch
        {
            result?.Dispose();

            throw;
        }
    }

    private static Dictionary<IProperty, object?> Locator(
        GraphHostMutationPlan.EntrySnapshot entry,
        bool original,
        GraphHostProofSaveAttempt? attempt
    )
    {
        var properties = entry.EntityType.FindPrimaryKey()
                ?.Properties
            ?? throw Invalid("The selected Host owner has no complete physical primary locator.");

        var result = new Dictionary<IProperty, object?>(properties.Count);

        // WHY: Keep ordered index access to snapshot the physical locator in its existing coordinate order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < properties.Count; index++)
        {
            var property = properties[index];
            result.Add(
                property,
                attempt is null
                    ? entry.Value(property, original)
                    : entry.FinalValue(property, attempt));
        }

        return result;
    }

    private static Dictionary<IProperty, object?> SourceLocator(
        GraphHostMutationPlan.EntrySnapshot entry,
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, IProperty> aliases,
        bool original,
        GraphHostProofSaveAttempt? attempt
    )
    {
        var result = new Dictionary<IProperty, object?>();

        var properties = GraphRelationalSourceQuery.Locator(source);

        // WHY: Use indexed traversal of the property list to snapshot each physical locator coordinate in its existing
        // order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var propertyIndex = 0; propertyIndex < properties.Count; propertyIndex++)
        {
            var property = properties[propertyIndex];

            var actual = aliases[property];
            var value = attempt is null
                ? entry.Value(actual, original)
                : entry.FinalValue(actual, attempt);

            var actualMapping = actual.GetRelationalTypeMapping();
            var declaredMapping = property.GetRelationalTypeMapping();
            var provider = actualMapping.Converter?.ConvertToProvider(value) ?? value;
            result.Add(property, declaredMapping.Converter?.ConvertFromProvider(provider) ?? provider);
        }

        return result;
    }

    private static bool UnknownLocator(
        GraphHostMutationPlan.EntrySnapshot entry
    ) => entry.EntityType.FindPrimaryKey()!.Properties.Any(entry.IsUnknown);

    private void Reserve(
        long count
    )
    {
        _plan.Execution.Retain(count);
        _reserved += count;
    }

    private void Release(
        IDisposable? owned
    )
    {
        try
        {
            owned?.Dispose();
        }
        catch (Exception cleanup)
        {
            // WHY: Every owned snapshot must release after a failed Host child. The original
            // failure remains primary; successful execution promotes recorded cleanup at its boundary.
            _root.Boundary.RecordCleanup(cleanup);
        }
    }

    private async Task ReleasePhysicalSetAsync(
        GraphRelationalHostPhysicalSet? owned
    )
    {
        if (owned is null)
        {
            return;
        }

        try
        {
            await owned
                .DisposeAsync()
                .ConfigureAwait(false);
        }
        catch (Exception cleanup)
        {
            _root.Boundary.RecordCleanup(cleanup);
        }
    }
}
