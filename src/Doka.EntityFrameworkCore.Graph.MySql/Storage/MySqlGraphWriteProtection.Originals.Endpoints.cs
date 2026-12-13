namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Resolves original endpoints and their temporary native witness ownership under held addresses.</summary>
internal sealed partial class MySqlGraphWriteProtection
{
    /// <summary>
    /// Resolves an actual stored original's principal rows for one bounded derived insertion.
    /// </summary>
    internal ValueTask<OriginalEndpoints> ReadOriginalEndpointsAsync(
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        CancellationToken cancellationToken
    ) => ReadOriginalEndpointsCoreAsync(source, root, row, null, cancellationToken);

    /// <summary>Borrows one genuine current page for its native original and endpoint structure.</summary>
    internal ValueTask<OriginalEndpoints> ReadOriginalEndpointsAsync(
        CurrentPage page,
        object?[] row,
        CancellationToken cancellationToken
    )
    {
        page.RequireRow(page.Owner, row);

        return ReadOriginalEndpointsCoreAsync(page.Source, page.Root, row, page, cancellationToken);
    }

    private async ValueTask<OriginalEndpoints> ReadOriginalEndpointsCoreAsync(
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        CurrentPage? page,
        CancellationToken cancellationToken
    )
    {
        Validate();
        root.ValidateOwner(Frame, source, GraphKey, this);

        if (source.Kind is not GraphSourceKind.Edge
            || Descriptor.Sources.All(candidate => !ReferenceEquals(candidate, source)))
        {
            throw new InvalidOperationException("Stored endpoints require this frame's actual original source.");
        }

        // WHY: A verified directed original has exactly the held native primary key.
        // Its two restrictive FKs use the same domain as the locked principal rows.
        // The receipt borrows their canonical values and never releases their ownership.
        var original = _verifiedInsertion
            ?? (_originals.Count == 1
                ? _originals[0]
                : null);

        if (page is null
            && original is not null
            && IsVerifiedJournalOriginal(original)
            && ReferenceEquals(original.Source, source)
            && ReferenceEquals(original.Root, root)
            && ReferenceEquals(original.Values, row)
            && From is { } fromRow
            && To is { } toRow)
        {
            Frame.Validate(cancellationToken);

            return new OriginalEndpoints(this, [], fromRow, toRow, EdgeKind.Directed, _arcs);
        }

        var start = _rows.Count;

        try
        {
            var from = await ReadOriginalEndpointAsync(source.SourceKey!, root, row, cancellationToken)
                .ConfigureAwait(false);

            var to = await ReadOriginalEndpointAsync(source.TargetKey!, root, row, cancellationToken)
                .ConfigureAwait(false);

            var shape = await ReadStoredOriginalArcsCoreAsync(source, root, row, page, cancellationToken)
                .ConfigureAwait(false);

            Validate();

            return new OriginalEndpoints(
                this,
                _rows
                    .Skip(start)

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray(),
                from,
                to,
                shape.Kind,
                shape.Arcs);
        }
        catch (Exception primary)
        {
            // WHY: A second endpoint or final native comparison can fail after the first snapshot
            // was acquired. Release only this producer's captures, preserving the originating failure.
            var owned = _rows
                .Skip(start)
                .ToArray();

            ReleaseEndpointRows(owned, primary);

            throw;
        }
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Captures actual current principal witnesses through the endpoint's declared native binding.</summary>
    private async ValueTask<ProtectedRow> ReadOriginalEndpointAsync(
        GraphKeyDescriptor endpoint,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        CancellationToken cancellationToken
    )
    {
        var parts = endpoint.BindingKind is GraphEndpointBindingKind.Direct
            ? root.Components(endpoint, row)
            : null;

        ProtectedRow? found = null;

        // WHY: Visit the immutable source declarations in their captured order without retaining
        // another candidate collection or inventing CLR ordering for native key values.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < Descriptor.Sources.Count; sourceIndex++)
        {
            var source = Descriptor.Sources[sourceIndex];

            if (!IsEndpointSource(source, endpoint)
                || source.Key is not { } identity)
            {
                continue;
            }

            var values = ScopeValues(source);

            if (endpoint.BindingKind is GraphEndpointBindingKind.PrincipalJoin)
            {
                if (!BindPrincipal(source, endpoint, root, row, values))
                {
                    continue;
                }
            }
            else if (parts is not null)
            {
                if (!await MatchLiteralPartsAsync(identity, parts, cancellationToken)
                    .ConfigureAwait(false))
                {
                    continue;
                }

                BindParts(identity, parts, values);
            }
            else
            {
                throw Invariant("The stored original endpoint has an unknown native binding kind.");
            }

            MySqlGraphNativeProtectionRead.Prefix? nativeAddress = null;

            if (TryRequireSourceScope(source) is null)
            {
                // WHY: Only the completed unfiltered physical barrier covers every declared source
                // and alias already. Reuse that same authority as RequireNodeAsync; current Capture
                // below still checks this endpoint's actual participation and complete native address.
                var table = SourceWitnesses.ModelTable(source.Metadata);

                var guard = await MySqlGraphNativeIndexQualification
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
                        guard,
                        cancellationToken,
                        MySqlGraphWriterLock.Share)
                    .ConfigureAwait(false);

                nativeAddress = completed
                    .RequireNativePrefix(Frame, table)
                    .Primary(Frame, table);
            }

            var principal = await CaptureReadbackAsync(source, values, cancellationToken, nativeAddress)
                .ConfigureAwait(false);

            if (principal is null
                || !await CanAddressEndpointAsync(endpoint, principal, cancellationToken)
                    .ConfigureAwait(false))
            {
                continue;
            }

            if (found is not null
                && !await SamePhysicalAsync(found, principal, cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Invariant("A stored canonical endpoint resolves to different participating native principals.");
            }

            found ??= principal;
        }

        return found
            ?? throw new GraphReferenceException(
                GraphReferenceRole.Node,
                "A stored original endpoint is absent from its actual current graph population.");
    }

    private static bool IsEndpointSource(
        GraphSourceDescriptor source,
        GraphKeyDescriptor endpoint
    ) => source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode
        && source.Key is { } identity
        && identity.CanonicalType == endpoint.CanonicalType
        && (endpoint.PrincipalSourcePath is not { } path || source.Path == path);

    // WHY: Key values carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as object.
    private static bool BindPrincipal(
        GraphSourceDescriptor source,
        GraphKeyDescriptor endpoint,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        Dictionary<IProperty, object?> values
    )
    {
        if (source.Metadata.Name != endpoint.PrincipalEntityName
            || endpoint.PrincipalSourcePath is null)
        {
            return false;
        }

        for (var index = 0; index < endpoint.DependentForeignKey.Count; index++)
        {
            values[endpoint.PrincipalKey[index].Metadata] =
                root.Value(row, endpoint.DependentForeignKey[index].Metadata);
        }

        return true;
    }

    // WHY: Key values carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as object.
    private static void BindParts(
        GraphKeyDescriptor identity,
        object?[] parts,
        Dictionary<IProperty, object?> values
    )
    {
        for (var index = 0; index < identity.Components.Count; index++)
        {
            if (identity.Components[index].Property is { } property)
            {
                values[property.Metadata] = parts[index];
            }
        }
    }

    /// <summary>Releases one temporary producer's snapshots, retaining ordered cleanup failures.</summary>
    private Exception? ReleaseEndpointRows(
        ProtectedRow[] rows,
        Exception? failure
    )
    {
        foreach (var row in rows)
        {
            _rows.Remove(row);

            try
            {
                row.Dispose();
            }
            catch (Exception cleanup)
            {
                failure = MySqlGraphMutationCleanup.Append(_boundary, failure, cleanup);
            }
        }

        return failure;
    }

    /// <summary>
    /// Checks a declared endpoint's full literal/principal family before reading FK values or selecting a source.
    /// </summary>
    private async ValueTask<bool> CanAddressEndpointAsync(
        GraphKeyDescriptor endpoint,
        ProtectedRow principal,
        CancellationToken cancellationToken
    )
    {
        Validate();

        if (!_rows.Contains(principal)
            || Descriptor.Sources.All(source => !(ReferenceEquals(source.SourceKey, endpoint)
                || ReferenceEquals(source.TargetKey, endpoint))))
        {
            throw new InvalidOperationException(
                "Endpoint admission requires this frame's declared key and protected node.");
        }

        if (endpoint.PrincipalSourcePath is not null
            || endpoint.BindingKind is GraphEndpointBindingKind.PrincipalJoin)
        {
            var declared = Descriptor.Sources.SingleOrDefault(source => source.Path == endpoint.PrincipalSourcePath);
            var metadata = _binding.Context.Model.FindEntityType(endpoint.PrincipalEntityName!);

            if (declared is null
                || metadata is null
                || !ReferenceEquals(declared.Metadata, metadata))
            {
                throw Invariant("A joined endpoint lost its actual selected principal population.");
            }

            // WHY: Identical CLR property names, GUIDs or column layouts do not identify a
            // different principal root. The compiler binds one actual population and its key family.
            if (!ReferenceEquals(declared, principal.Source)
                || !ReferenceEquals(metadata, principal.Source.Metadata))
            {
                return false;
            }
        }
        else if (endpoint.BindingKind is not GraphEndpointBindingKind.Direct)
        {
            throw Invariant("A declared endpoint has an unknown native binding kind.");
        }

        var identity = principal.Source.Key
            ?? throw Invariant("The protected principal has no complete canonical node key.");

        if (endpoint.CanonicalType != identity.CanonicalType
            || endpoint.CanonicalPaths.Count != identity.CanonicalPaths.Count
            || endpoint
                .CanonicalPaths
                .Where((path, index) =>
                    !path.SequenceEqual(identity.CanonicalPaths[index]))
                .Any())
        {
            throw Invariant("An endpoint differs from its protected principal's complete canonical coordinate shape.");
        }

        var components = principal.Root.Components(identity, principal.Values);

        return await MatchLiteralPartsAsync(endpoint, components, cancellationToken)
            .ConfigureAwait(false);
    }
}
