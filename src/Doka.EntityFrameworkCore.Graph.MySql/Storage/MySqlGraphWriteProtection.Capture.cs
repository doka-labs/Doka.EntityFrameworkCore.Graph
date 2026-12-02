namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Captures current scalar witnesses and canonical equality under the existing source authority.</summary>
internal sealed partial class MySqlGraphWriteProtection
{
    private async ValueTask<MySqlGraphNativeProtectionRead> DrainAsync(
        MySqlGraphMutationTable table,
        IReadOnlyDictionary<IProperty, object?> values,
        IReadOnlyDictionary<IProperty, object?>? alternative,
        string index,
        CancellationToken cancellationToken,
        MySqlGraphWriterLock locking = MySqlGraphWriterLock.Update
    )
    {
        // WHY: The sole native range producer captures the prefix once and chooses wide S
        // versus constant X projection. This caller never rebuilds that native statement.
        MySqlGraphNativeProtectionRead? protectionRead = null;
        Exception? failure = null;

        try
        {
            var opened = await MySqlGraphNativeProtectionRead
                .OpenRangeAsync(
                    Frame,
                    table,
                    values,
                    locking,
                    cancellationToken,
                    alternative)
                .ConfigureAwait(false);

            protectionRead = opened.Read;

            if (opened.Index != index)
            {
                throw Unsupported("The actual source guard changed before its protected native read.");
            }

            while (await protectionRead
                .ReadNativeAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                // WHY: Every protected physical row is search work even when a later EF
                // participation predicate excludes it; the scanned population is never retained.
                Frame.Execution.AcquireTransition();
                Frame.Execution.Checkpoint(cancellationToken);
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(Frame.Boundary, protectionRead, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        var completed = protectionRead ?? throw Invariant("The native physical protection reader is absent.");

        if (Descriptor.Sources.Any(source => ReferenceEquals(source.Metadata, table.Metadata)))
        {
            var locator = await completed
                .CompleteLocatorAsync(cancellationToken)
                .ConfigureAwait(false);

            RetainSourceLocator(table.Metadata, locator);
        }
        else
        {
            await completed
                .CompleteAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        Frame.Validate(cancellationToken);

        return completed;
    }

    private ValueTask<bool> AcceptLiteralsAsync(
        GraphKeyDescriptor key,
        GraphKeyValue value,
        CancellationToken cancellationToken
    ) => MatchLiteralPartsAsync(key, value.Split(key), cancellationToken);

    private ValueTask<bool> MatchLiteralPartsAsync(
        GraphKeyDescriptor key,
        IReadOnlyList<object?> components,
        CancellationToken cancellationToken
    ) => MySqlGraphNativeLiteralEquality.MatchAsync(Frame, key, components, cancellationToken);

    private async ValueTask<ProtectedRow> RequireNodeAsync(
        GraphSourceKey key,
        CancellationToken cancellationToken
    )
    {
        ProtectedRow? found = null;

        // WHY: RequireNodeAsync walks Descriptor.Sources in stored order, completing each native operation before
        // advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < Descriptor.Sources.Count; index++)
        {
            var source = Descriptor.Sources[index];

            if (source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode)
                || source.Key is not { } identity
                || !await AcceptLiteralsAsync(identity, key, cancellationToken)
                    .ConfigureAwait(false))
            {
                continue;
            }

            var values = KeyValues(source, identity, key);
            MySqlGraphNativeProtectionRead.Prefix? nativeAddress = null;

            if (TryRequireSourceScope(source) is null)
            {
                var table = SourceWitnesses.ModelTable(source.Metadata);
                var guardIndex = await MySqlGraphNativeIndexQualification
                    .QualifyIndexAsync(
                        Frame,
                        table,
                        values.Keys.ToArray(),
                        cancellationToken)
                    .ConfigureAwait(false);

                var completed = await DrainAsync(
                        table,
                        values,
                        null,
                        guardIndex,
                        cancellationToken,
                        MySqlGraphWriterLock.Share)
                    .ConfigureAwait(false);

                nativeAddress = completed
                    .RequireNativePrefix(Frame, table)
                    .Primary(Frame, table);
            }

            var row = await CaptureAsync(source, values, cancellationToken, nativeAddress)
                .ConfigureAwait(false);

            if (row is null)
            {
                continue;
            }

            if (found is not null
                && !await SamePhysicalAsync(found, row, cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Invariant("One canonical node identity resolves to different protected native principals.");
            }

            found ??= row;
        }

        return found
            ?? throw new GraphReferenceException(
                GraphReferenceRole.Node,
                "A required endpoint is absent from its protected current graph population.");
    }

    private Dictionary<IProperty, object?> KeyValues(
        GraphSourceDescriptor source,
        GraphKeyDescriptor key,
        GraphKeyValue value
    )
    {
        if (key.BindingKind is not GraphEndpointBindingKind.Direct)
        {
            throw Unsupported("A canonical principal must be protected through its own direct source mapping.");
        }

        var parts = value.Split(key);
        var values = ScopeValues(source);

        for (var index = 0; index < key.Components.Count; index++)
        {
            if (key.Components[index].Property is { } property)
            {
                values[property.Metadata] = parts[index];
            }
        }

        return values;
    }
}
