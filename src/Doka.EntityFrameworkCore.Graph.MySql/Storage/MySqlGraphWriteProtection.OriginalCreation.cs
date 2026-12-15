namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphWriteProtection
{
    /// <summary>Binds creation to the actual held addition key and its qualified endpoint family.</summary>
    internal async ValueTask<CreationAddress?> BindOriginalCreationValuesAsync(
        GraphSourceDescriptor source,
        EdgeKind kind,
        CancellationToken cancellationToken
    )
    {
        Validate();

        if (_additionKey is null
            || From is not { } from
            || To is not { } to
            || source.Kind is not GraphSourceKind.Edge
            || Descriptor.Sources.All(candidate => !ReferenceEquals(candidate, source)))
        {
            throw new InvalidOperationException("Original creation requires this actual protected addition.");
        }

        await RequireClaimedStructureAsync(null, kind, cancellationToken)
            .ConfigureAwait(false);

        var forward = await CanAddressEndpointAsync(source.SourceKey!, from, cancellationToken)
                .ConfigureAwait(false)
            && await CanAddressEndpointAsync(source.TargetKey!, to, cancellationToken)
                .ConfigureAwait(false);

        var backward = kind is EdgeKind.Undirected
            && await CanAddressEndpointAsync(source.SourceKey!, to, cancellationToken)
                .ConfigureAwait(false)
            && await CanAddressEndpointAsync(source.TargetKey!, from, cancellationToken)
                .ConfigureAwait(false);

        if ((!forward && !backward)
            || (Descriptor.IsMultigraph
                && !await AcceptLiteralsAsync(source.Key!, _additionKey, cancellationToken)
                    .ConfigureAwait(false)))
        {
            return null;
        }

        var reversed = !forward;
        var values = EdgeAddress(
            source,
            reversed
                ? to
                : from,
            reversed
                ? from
                : to,
            kind);

        Dictionary<IProperty, object?> held;

        if (Descriptor.IsMultigraph)
        {
            held = KeyValues(source, source.Key!, _additionKey);

            foreach (var pair in held)
            {
                values[pair.Key] = pair.Value;
            }
        }
        else
        {
            held = new Dictionary<IProperty, object?>(values);
        }

        if (source.Metadata.FindDiscriminatorProperty() is { } discriminator)
        {
            var value = source.Metadata.GetDiscriminatorValue()
                ?? throw Unsupported("The selected TPH source has no retained actual discriminator value.");

            if (!await MatchCreationDiscriminatorAsync(source, values, discriminator, value, cancellationToken)
                .ConfigureAwait(false))
            {
                return null;
            }

            // WHY: The selected EF leaf owns this structural constant; Host initialization is not invoked.
            values[discriminator] = value;
        }

        var address = RetainCreationAddress(
            source,
            held,
            from,
            to,
            kind,
            forward,
            backward,
            reversed);

        return new CreationAddress(this, source, address, values, kind);
    }

    /// <summary>Forwards mapped discriminator equality without an additional asynchronous state machine.</summary>
    private ValueTask<bool> MatchCreationDiscriminatorAsync(
        GraphSourceDescriptor source,
        Dictionary<IProperty, object?> values,
        IProperty discriminator,
        object value,
        CancellationToken cancellationToken
    )
    {
        if (!values.TryGetValue(discriminator, out var supplied))
        {
            return ValueTask.FromResult(true);
        }

        var creation =
            source.CreationProperties.SingleOrDefault(item => ReferenceEquals(item.Property.Metadata, discriminator));

        if (creation?.Property.NativeFacts is not { Count: 1 } facts)
        {
            throw Unsupported("The selected discriminator has no qualified native creation-column facts.");
        }

        return MySqlGraphNativeLiteralEquality.MatchMappedAsync(
            Frame,
            discriminator.GetRelationalTypeMapping(),
            facts[0].Collation,
            supplied,
            value,
            cancellationToken);
    }

    /// <summary>Retains the complete creation address under this operation's existing native barrier.</summary>
    private OriginalAddress RetainCreationAddress(
        GraphSourceDescriptor source,
        Dictionary<IProperty, object?> held,
        ProtectedRow from,
        ProtectedRow to,
        EdgeKind kind,
        bool forward,
        bool backward,
        bool reversed
    )
    {
        _originalAddresses ??= [];

        if (!_originalAddresses.TryGetValue(source, out var address))
        {
            // WHY: The no-adjacency route already holds its complete unfiltered physical
            // scope. Retain its exact logical address only when an actual creation consumes it.
            if (TryRequireSourceScope(source) is null)
            {
                throw Invariant("The addition source has no actual held physical or logical barrier.");
            }

            var table = SourceWitnesses.ModelTable(source.Metadata);

            var reverse = !Descriptor.IsMultigraph && forward && backward
                ? EdgeAddress(
                    source,
                    reversed
                        ? from
                        : to,
                    reversed
                        ? to
                        : from,
                    kind)
                : null;

            address = new OriginalAddress(table, held, reverse, null);
            _originalAddresses.Add(source, address);
        }

        return address;
    }

    /// <summary>
    /// Reads the inserted row through its same held address and verifies actual structure and participation.
    /// </summary>
    internal async ValueTask<ProtectedRow> ReadInsertedOriginalAsync(
        GraphSourceDescriptor source,
        CreationAddress creation,
        CancellationToken cancellationToken
    )
    {
        Validate();
        creation.Require(this, source);
        var row = await CaptureReadbackAsync(
                source,
                creation.Address.Forward,
                cancellationToken,
                creation.Address.Native?.Primary(Frame, creation.Address.Table))
            .ConfigureAwait(false);

        if (row is null
            && creation.Address.Reverse is { } reverse)
        {
            row = await CaptureReadbackAsync(
                    source,
                    reverse,
                    cancellationToken,
                    creation.Address.Native?.Alternative(Frame, creation.Address.Table))
                .ConfigureAwait(false);
        }

        if (row is null)
        {
            throw Invariant("The inserted original does not participate at its exact held native address.");
        }

        await RequireOriginalAddressAsync(source, row.Root, row.Values, cancellationToken)
            .ConfigureAwait(false);

        // WHY: Only the actual post-insert primary-key comparison proves that the stored
        // directed edge references the held principals. The requested key alone is insufficient.
        if (HasJournalAddress)
        {
            _verifiedInsertion = row;
        }

        await RequireClaimedStructureAsync(row, creation.Kind, cancellationToken)
            .ConfigureAwait(false);

        return row;
    }
}
