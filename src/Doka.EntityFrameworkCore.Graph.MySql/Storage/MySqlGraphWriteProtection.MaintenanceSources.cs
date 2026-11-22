namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWriteProtection
{
    /// <summary>Owns actual complete maintenance barriers and bounded current-source cursors.</summary>
    internal sealed class MaintenanceScope : IDisposable
    {
        private readonly List<CurrentSource> _sources = [];
        private MySqlGraphObservedRelations? _observedRelations;
        private MySqlGraphWriteProtection? _protection;
        private bool _published;

        internal MaintenanceScope(
            MySqlGraphWriteProtection protection,
            bool borrowed = false
        )
        {
            if (!borrowed
                && protection._acquisitionKind is not (AcquisitionKind.Inspection
                    or AcquisitionKind.Rebuild
                    or AcquisitionKind.Online))
            {
                throw InvalidOperation();
            }

            _protection = protection;
            IsCurrentReadback = borrowed;
        }

        /// <summary>Gets the same native protection after checking its actual lifetime.</summary>
        internal MySqlGraphWriteProtection Protection
        {
            get
            {
                var protection = _protection ?? throw new ObjectDisposedException(nameof(MaintenanceScope));
                protection.Validate();

                return protection;
            }
        }

        /// <summary>Registers the concrete lazy scratch owner before any observed population starts effects.</summary>
        internal MySqlGraphObservedRelations ObservedRelations
        {
            get
            {
                _ = Protection;

                return _observedRelations ??= new MySqlGraphObservedRelations(this);
            }
        }

        internal GenerationProtection.HeaderObservation Header => Protection.GenerationState.Header;

        internal IReadOnlyList<GenerationProtection.GenerationObservation> ObservedGenerations => Protection
            .GenerationState.ObservedGenerations;

        internal long EffectVersion => Protection._maintenanceEffectVersion;
        internal bool IsCurrentReadback { get; }

        internal int ShapeFormat => Protection.Shape.Format;
        internal ReadOnlyMemory<byte> ShapeDigest => Protection.Shape.Digest;
        internal ReadOnlyMemory<byte> ShapeDocument => Protection.Shape.Document;

        public void Dispose() => GraphReadCleanup.Throw(Release(null));

        /// <summary>Reobserves only actually requested populations before the source stage is sealed.</summary>
        internal ValueTask ObserveCreatedRelationsAsync(
            CancellationToken cancellationToken
        ) => _observedRelations?.ObserveAllAsync(cancellationToken) ?? ValueTask.CompletedTask;

        /// <summary>Quiesces the captured owner without forward validation after cancellation or failure.</summary>
        internal ValueTask QuiesceObservedAsync() => _observedRelations?.DisposeAsync() ?? ValueTask.CompletedTask;

        /// <summary>Opens the actual declared participation source under the already acquired barriers.</summary>
        internal CurrentSource OpenSource(
            GraphSourceDescriptor source
        ) => OpenSource(source, RequiredProperties(source));

        /// <summary>Reads only current originals still absent from the owned online target.</summary>
        internal CurrentSource OpenOnlineSource(
            GraphSourceDescriptor source,
            LambdaExpression missing
        )
        {
            if (Protection._acquisitionKind is not AcquisitionKind.Online)
            {
                throw InvalidOperation();
            }

            return OpenFeatureSource(source, RequiredProperties(source), missing);
        }

        /// <summary>Projects selected scalar roles through the same actual current structural source.</summary>
        internal CurrentSource OpenSource(
            GraphSourceDescriptor source,
            IReadOnlyList<IProperty> selected
        )
        {
            var protection = Protection;

            if (protection.Descriptor.Sources.All(candidate => !ReferenceEquals(candidate, source))
                || source.Kind is not (GraphSourceKind.Instance
                    or GraphSourceKind.Node
                    or GraphSourceKind.HostNode
                    or GraphSourceKind.Edge))
            {
                throw InvalidOperation();
            }

            return OpenFeatureSource(source, selected, null);
        }

        /// <summary>Applies complete declared owner participation before bounded current feature paging.</summary>
        /// <remarks>The caller keeps an originating point page live until its dependent source has ended.</remarks>
        internal CurrentSource OpenFeatureSource(
            GraphSourceDescriptor source,
            IReadOnlyList<IProperty> selected,
            LambdaExpression? participation,
            MySqlGraphNativeReadDependency dependency = default,
            MySqlGraphNativeProtectionRead.Prefix? nativeAddress = null
        )
        {
            var protection = Protection;

            if (protection.Descriptor.Sources.All(candidate => !ReferenceEquals(candidate, source)))
            {
                throw InvalidOperation();
            }

            var root = protection.SourceWitnesses.BindMaintenance(
                this,
                source,
                selected,
                participation,
                dependency,
                nativeAddress: nativeAddress);

            var current = new CurrentSource(this, source, root);
            _sources.Add(current);

            return current;
        }

        /// <summary>Restricts one current source inside its native locking statement using actual row inputs.</summary>
        internal CurrentSource OpenFeatureSource(
            GraphSourceDescriptor source,
            IReadOnlyList<IProperty> selected,
            LambdaExpression? participation,
            MySqlGraphNativeReadDependency.RowInputs inputs,
            IReadOnlyList<(int Input, IProperty Property)> uses
        )
        {
            var protection = Protection;
            inputs.RequireCurrent(protection.Frame, protection.Descriptor);

            return OpenInputFeatureSource(
                protection,
                source,
                selected,
                participation,
                inputs,
                uses,
                inputs.Dependency);
        }

        /// <summary>Borrows one captured private row together with its exact observed principal populations.</summary>
        internal CurrentSource OpenObservedFeatureSource(
            GraphSourceDescriptor source,
            IReadOnlyList<IProperty> selected,
            LambdaExpression? participation,
            MySqlGraphObservedRelation.ObservedQueryInputs inputs,
            IReadOnlyList<(int Input, IProperty Property)> uses
        )
        {
            var protection = Protection;
            inputs.RequireCurrent(protection.Frame, protection.Descriptor);
            var row = inputs.RequirePrivateInputs();
            row.RequireCurrent(protection.Frame, protection.Descriptor);
            var dependency = MySqlGraphNativeReadDependency.FromObservedInputs(inputs);

            return OpenInputFeatureSource(
                protection,
                source,
                selected,
                participation,
                row,
                uses,
                dependency);
        }

        private CurrentSource OpenInputFeatureSource(
            MySqlGraphWriteProtection protection,
            GraphSourceDescriptor source,
            IReadOnlyList<IProperty> selected,
            LambdaExpression? participation,
            MySqlGraphNativeReadDependency.RowInputs inputs,
            IReadOnlyList<(int Input, IProperty Property)> uses,
            MySqlGraphNativeReadDependency dependency
        )
        {
            dependency.RequireCurrent(protection.Frame, protection.Descriptor);

            if (protection.Descriptor.Sources.All(candidate => !ReferenceEquals(candidate, source)))
            {
                throw InvalidOperation();
            }

            var root = protection.SourceWitnesses.BindMaintenance(
                this,
                source,
                selected,
                participation,
                dependency,
                inputs,
                uses);

            var current = new CurrentSource(this, source, root);
            _sources.Add(current);

            return current;
        }

        /// <summary>Returns only an endpoint purpose preselected under this unit's actual native barriers.</summary>
        internal CanonicalPrincipalRead CanonicalPrincipal(
            GraphSourceDescriptor dependent,
            GraphKeyDescriptor endpoint
        )
        {
            var protection = Protection;
            var purpose = protection._canonicalPrincipals?.SingleOrDefault(read =>
                    ReferenceEquals(read.Dependent, dependent) && ReferenceEquals(read.Endpoint, endpoint))
                ?? throw Invariant("Select the actual canonical endpoint before acquiring this maintenance unit.");

            purpose.ValidateOwner(protection);

            return purpose;
        }

        /// <summary>Reads Host canonical principals while retaining all native and EF source obligations.</summary>
        internal CurrentSource OpenCanonicalPrincipal(
            CanonicalPrincipalRead purpose,
            IReadOnlyList<IProperty> selected,
            LambdaExpression? participation = null,
            MySqlGraphNativeReadDependency dependency = default
        )
        {
            var protection = Protection;
            purpose.ValidateOwner(protection);
            var root = MySqlGraphWriterSourceQuery.BindCanonicalPrincipal(purpose, selected, participation, dependency);
            var current = new CurrentSource(this, purpose.Source, root, purpose);
            _sources.Add(current);

            return current;
        }

        /// <summary>Restricts the exact canonical purpose inside its original current locking statement.</summary>
        internal CurrentSource OpenCanonicalPrincipal(
            CanonicalPrincipalRead purpose,
            IReadOnlyList<IProperty> selected,
            LambdaExpression? participation,
            MySqlGraphNativeReadDependency.RowInputs inputs,
            IReadOnlyList<(int Input, IProperty Property)> uses
        )
        {
            var protection = Protection;
            purpose.ValidateOwner(protection);
            inputs.RequireCurrent(protection.Frame, protection.Descriptor);
            var root = MySqlGraphWriterSourceQuery.BindCanonicalPrincipal(
                purpose,
                selected,
                participation,
                inputs.Dependency,
                inputs,
                uses);

            var current = new CurrentSource(this, purpose.Source, root, purpose);
            _sources.Add(current);

            return current;
        }

        /// <summary>Validates already captured proofs without acquiring a new ordinary baseline.</summary>
        internal ValueTask ValidateCapturedProofsAsync(
            CancellationToken cancellationToken
        ) => Protection._sourceGuard?.ValidateCapturedProofsAsync(cancellationToken) ?? ValueTask.CompletedTask;

        /// <summary>Requires the preacquired complete private range and installed storage qualification.</summary>
        internal ValueTask RequireProofStorageAsync(
            GraphPrivateProofSchema.Binding binding,
            CancellationToken cancellationToken
        )
        {
            var protection = Protection;
            protection.Frame.Validate(cancellationToken);
            _ = protection.RequireProofStorage(binding);

            return ValueTask.CompletedTask;
        }

        /// <summary>Opens only the actual shared-schema private projection prepared before any source read.</summary>
        internal PrivateProofSource OpenProofSource(
            GraphPrivateProofSchema.Binding binding
        ) => PrivateProofSource.Create(this, binding);

        internal static IProperty[] RequiredProperties(
            GraphSourceDescriptor source
        )
        {
            var properties = GraphModelFactSelection
                .ImplicitPresenceProperties(source.Metadata)
                .Cast<IProperty>()
                .ToList();

            Add(source.GraphKey);
            Add(source.Key);
            Add(source.SourceKey);
            Add(source.TargetKey);

            if (source.EdgeKind is { } kind)
            {
                properties.Add(kind.Metadata);
            }

            return properties
                .Distinct()
                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();

            void Add(
                GraphKeyDescriptor? key
            )
            {
                if (key is null)
                {
                    return;
                }

                var mapped = key.BindingKind is GraphEndpointBindingKind.PrincipalJoin
                    ? key.DependentForeignKey
                    : key.Properties;

                // WHY: RequiredProperties appends mapped entries directly in their existing traversal order.
                // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
                for (var index = 0; index < mapped.Count; index++)
                {
                    properties.Add(mapped[index].Metadata);
                }
            }
        }

        /// <summary>Requires this actual rebuilding acquisition and its retained or owned-target generation.</summary>
        internal void RequireRebuildGeneration(
            ulong generation
        )
        {
            var protection = Protection;

            if (_published
                || protection._acquisitionKind is not (AcquisitionKind.Rebuild or AcquisitionKind.Online)
                || protection.GenerationState.TargetGeneration is null)
            {
                throw InvalidOperation();
            }

            protection.GenerationState.RequireGeneration(generation);
        }

        /// <summary>Rechecks actual current instance existence while the complete barriers remain held.</summary>
        internal ValueTask RecheckInstanceAsync(
            CancellationToken cancellationToken
        ) => Protection.RequireGraphAsync(cancellationToken);

        /// <summary>Ends the mutating acquisition only after the exact native publication succeeded.</summary>
        internal void MarkPublished()
        {
            RequireRebuildGeneration(Protection.GenerationState.TargetGeneration ?? throw InvalidOperation());
            _published = true;
        }

        /// <summary>Attempts every owned cursor and protection cleanup without replacing an existing failure.</summary>
        internal Exception? Release(
            Exception? failure
        )
        {
            if (_protection is not { } protection)
            {
                return failure;
            }

            _protection = null;

            // WHY: Release _sources entries in traversal order and merge each cleanup failure before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
            for (var index = 0; index < _sources.Count; index++)
            {
                failure = _sources[index]
                    .Release(failure, protection.Frame.Boundary);
            }

            _sources.Clear();

            if (IsCurrentReadback)
            {
                return failure;
            }

            var cleanup = GraphReadCleanup.Capture(protection, null);

            return cleanup is null
                ? failure
                : MySqlGraphMutationCleanup.Append(protection.Frame.Boundary, failure, cleanup);
        }

        internal void RemoveSource(
            CurrentSource source
        ) => _sources.Remove(source);

        private static InvalidOperationException InvalidOperation() => new(
            "The maintenance work does not belong to this actual protected acquisition.");
    }

    /// <summary>Opens physical proof cursors under the original qualified private graph-address range.</summary>
    /// <remarks>
    /// The caller owns each returned cursor and page. They remain tied to the original native range
    /// and frame. This facade never supplies a Host query, source participation or an ordinary baseline.
    /// </remarks>
    internal sealed class PrivateProofSource : IDisposable
    {
        private readonly GraphPrivateProofSchema.Binding _binding;
        private readonly MySqlGraphPhysicalSource.Range _range;
        private readonly IProperty[] _selected;
        private MaintenanceScope? _owner;

        private PrivateProofSource(
            MaintenanceScope owner,
            GraphPrivateProofSchema.Binding binding,
            MySqlGraphPhysicalSource.Range range
        )
        {
            _owner = owner;
            _binding = binding;
            _range = range;
            _selected = binding
                .Address
                .Concat(binding.Components)
                .Distinct()
                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();
        }

        /// <summary>Gets the actual prepared schema binding instead of a synthetic caller projection.</summary>
        internal GraphPrivateProofSchema.Binding Binding
        {
            get
            {
                RequireCurrent();

                return _binding;
            }
        }

        /// <summary>Borrows only the fresh native domains transferred by this storage's actual qualifier.</summary>
        internal MySqlGraphNativeColumnFacts.ProtectedColumns Columns
        {
            get
            {
                RequireCurrent();

                return (_owner ?? throw new ObjectDisposedException(nameof(PrivateProofSource)))
                    .Protection.RequireProofStorage(_binding)
                    .Columns;
            }
        }

        /// <summary>Ends cursor creation without releasing the Scope-owned native range.</summary>
        public void Dispose() => _owner = null;

        /// <summary>Derives this read facade only from storage prepared before source inspection.</summary>
        internal static PrivateProofSource Create(
            MaintenanceScope owner,
            GraphPrivateProofSchema.Binding binding
        )
        {
            var prepared = owner.Protection.RequireProofStorage(binding);

            return new PrivateProofSource(owner, prepared.Binding, prepared.Range);
        }

        /// <summary>Requires the same preacquired private range and live maintenance frame.</summary>
        internal void RequireCurrent()
        {
            var owner = _owner ?? throw new ObjectDisposedException(nameof(PrivateProofSource));
            var prepared = owner.Protection.RequireProofStorage(_binding);

            if (!ReferenceEquals(prepared.Range, _range))
            {
                throw Invariant("The private cursor does not belong to its actual prepared storage range.");
            }
        }

        /// <summary>Borrows the actual once-bound private graph coordinate for a complete native PK probe.</summary>
        internal MySqlGraphPhysicalSource.PrefixPointInput PrefixPoint(
            IProperty actualStoredProperty
        )
        {
            RequireCurrent();
            var frame = (_owner ?? throw new ObjectDisposedException(nameof(PrivateProofSource))).Protection.Frame;

            return _range.PrefixPoint(frame, actualStoredProperty);
        }

        /// <summary>Opens a caller-owned genuine native cursor independent of EF query filters.</summary>
        internal MySqlGraphPhysicalSource.Cursor OpenCursor(
            IReadOnlyList<MySqlGraphNativeProtectionRead.Comparison>? comparisons = null
        )
        {
            RequireCurrent();

            // WHY: IgnoreQueryFilters affects the complete EF query, including Host owner
            // subqueries. Native pages keep private rows complete while Host predicates stay intact.
            return _range.OpenCursor(_selected, comparisons);
        }

        /// <summary>Reads bounded complete private PK groups through this same genuine held native range.</summary>
        internal async ValueTask<MySqlGraphPhysicalSource.Page?> ReadGroupsAsync(
            IReadOnlyList<MySqlGraphPhysicalSource.PointGroup> groups,
            CancellationToken cancellationToken
        )
        {
            RequireCurrent();
            var boundary = (_owner ?? throw new ObjectDisposedException(nameof(PrivateProofSource)))
                .Protection.Frame.Boundary;

            var page = await _range
                .ReadGroupsAsync(_selected, groups, cancellationToken)
                .ConfigureAwait(false);

            try
            {
                RequireCurrent();

                return page;
            }
            catch (Exception primary)
            {
                var cleanup = GraphReadCleanup.Capture(page, null);
                GraphReadCleanup.Throw(
                    cleanup is null
                        ? primary
                        : MySqlGraphMutationCleanup.Append(boundary, primary, cleanup));

                throw;
            }
        }
    }

    /// <summary>
    /// Reads bounded current scalar pages from one actual protected source and owns its seek position.
    /// </summary>
    internal sealed class CurrentSource : IDisposable
    {
        private readonly MySqlGraphMutationBoundary _boundary;
        private readonly CanonicalPrincipalRead? _canonical;
        private readonly MaintenanceScope _owner;
        private readonly GraphSourceDescriptor _source;
        private CurrentSource? _attachedTo;
        private CanonicalCompletion _canonicalCompletion;
        private List<CurrentSource>? _canonicalParents;
        private CurrentPage? _page;
        private MySqlGraphWriterSourceQuery.BoundRoot? _root;

        internal CurrentSource(
            MaintenanceScope owner,
            GraphSourceDescriptor source,
            MySqlGraphWriterSourceQuery.BoundRoot root,
            CanonicalPrincipalRead? canonical = null
        )
        {
            _owner = owner;
            _source = source;
            _boundary = owner.Protection.Frame.Boundary;
            _root = root;
            _canonical = canonical;

            if (canonical is not null)
            {
                canonical.ValidateOwner(owner.Protection);
                root.RequireCanonicalPurpose(canonical);

                if (!ReferenceEquals(canonical.Source, source))
                {
                    throw Invariant("The canonical cursor differs from its actual principal source.");
                }
            }
        }

        public void Dispose()
        {
            if (_attachedTo is not null)
            {
                throw Invariant("The attached canonical source must be released by its actual child owner.");
            }

            var failure = Release(null, _boundary);
            _owner.RemoveSource(this);
            GraphReadCleanup.Throw(failure);
        }

        /// <summary>Transfers one successfully observed canonical parent into this child's cleanup order.</summary>
        internal void AttachCanonicalParent(
            CurrentSource parent
        )
        {
            ObjectDisposedException.ThrowIf(_root is null, this);
            ArgumentNullException.ThrowIfNull(parent);
            var protection = _owner.Protection;

            if (!ReferenceEquals(_owner, parent._owner)
                || parent._canonical is not { } purpose
                || parent._root is null
                || parent._attachedTo is not null
                || parent._canonicalCompletion is not (CanonicalCompletion.Page or CanonicalCompletion.Empty)
                || (parent._canonicalCompletion is CanonicalCompletion.Page
                    && parent._page is not { IsDisposed: false }))
            {
                throw Invariant("Attach only an observed live canonical parent from this exact maintenance scope.");
            }

            for (var owner = this; owner is not null; owner = owner._attachedTo)
            {
                if (ReferenceEquals(owner, parent))
                {
                    throw Invariant("A canonical source cannot own itself or one of its cleanup ancestors.");
                }
            }

            purpose.ValidateOwner(protection);
            (_canonicalParents ??= []).Add(parent);
            parent._attachedTo = this;
            _owner.RemoveSource(parent);
        }

        /// <summary>
        /// Gets this actual source's complete current locking query for bounded membership projections.
        /// </summary>
        internal IQueryable CurrentQuery()
        {
            _ = _owner.Protection;
            RequireCanonicalParents();

            if (_canonical is not null)
            {
                throw Invariant("Read actual canonical pages or observed EOF instead of exporting a canonical query.");
            }

            return (_root ?? throw new ObjectDisposedException(nameof(CurrentSource))).CurrentQuery();
        }

        /// <summary>Validates an already observed canonical page or EOF without exporting a query.</summary>
        internal void RequireCanonicalCurrent()
        {
            var protection = _owner.Protection;
            var root = _root ?? throw new ObjectDisposedException(nameof(CurrentSource));
            var canonical = _canonical ?? throw Invariant("This cursor has no actual canonical endpoint purpose.");
            canonical.ValidateOwner(protection);
            root.RequireCanonicalPurpose(canonical);
            RequireCanonicalParents();

            if (_canonicalCompletion is not (CanonicalCompletion.Page or CanonicalCompletion.Empty)
                || (_canonicalCompletion is CanonicalCompletion.Page && _page is not { IsDisposed: false }))
            {
                throw Invariant("The canonical cursor has no live successfully observed page or actual EOF.");
            }
        }

        internal async ValueTask<CurrentPage?> ReadAsync(
            int maximum,
            CancellationToken cancellationToken
        )
        {
            var protection = _owner.Protection;
            var root = _root ?? throw new ObjectDisposedException(nameof(CurrentSource));

            if (_attachedTo is not null)
            {
                throw Invariant("The attached canonical parent cannot advance independently of its child.");
            }

            RequireCanonicalParents();

            if (_page is { IsDisposed: false })
            {
                throw new InvalidOperationException("Dispose the previous current-source page before advancing.");
            }

            _canonicalCompletion = CanonicalCompletion.None;
            var rows = await root
                .ReadAsync(protection.Frame.Execution, maximum, cancellationToken)
                .ConfigureAwait(false);

            if (rows is not null
                || _canonical is not null)
            {
                try
                {
                    if (_owner.IsCurrentReadback)
                    {
                        // WHY: Proof readback consumes the already protected current owner. It cannot
                        // manufacture another before-membership page after source effects were sealed.
                        _canonical?.ValidateCurrent(protection.Frame, _source);
                    }
                    else if (_canonical is { } canonical)
                    {
                        await protection
                            .ObserveCanonicalPageAsync(canonical, root, rows, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    else if (rows is not null)
                    {
                        await protection
                            .ObserveSourcePageAsync(_source, root, rows, cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
                catch (Exception primary)
                {
                    var cleanup = GraphReadCleanup.Capture(rows, null);
                    var failure = cleanup is null
                        ? primary
                        : MySqlGraphMutationCleanup.Append(protection.Frame.Boundary, primary, cleanup);

                    GraphReadCleanup.Throw(root.ReleaseReadPage(failure));

                    throw;
                }
            }

            try
            {
                _page = rows is null
                    ? null
                    : CurrentPage.Create(_owner, _source, root, rows, _canonical);

                RequireCanonicalParents();

                if (_canonical is not null)
                {
                    _canonicalCompletion = rows is null
                        ? CanonicalCompletion.Empty
                        : CanonicalCompletion.Page;
                }

                return _page;
            }
            catch (Exception primary)
            {
                var page = _page;
                _page = null;
                var cleanup = GraphReadCleanup.Capture(page, null);
                var failure = cleanup is null
                    ? primary
                    : MySqlGraphMutationCleanup.Append(_boundary, primary, cleanup);

                cleanup = GraphReadCleanup.Capture(rows, null);

                if (cleanup is not null)
                {
                    failure = MySqlGraphMutationCleanup.Append(_boundary, failure, cleanup);
                }

                GraphReadCleanup.Throw(root.ReleaseReadPage(failure));

                throw;
            }
        }

        private void RequireCanonicalParents()
        {
            if (_canonicalParents is not { } parents)
            {
                return;
            }

            // WHY: Validate each canonical parent's pointer and completed observation before checking its parent chain.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var parentIndex = 0; parentIndex < parents.Count; parentIndex++)
            {
                var parent = parents[parentIndex];

                if (!ReferenceEquals(parent._attachedTo, this)
                    || parent._root is null
                    || parent._canonical is not { } purpose
                    || parent._canonicalCompletion is not (CanonicalCompletion.Page or CanonicalCompletion.Empty)
                    || (parent._canonicalCompletion is CanonicalCompletion.Page
                        && parent._page is not { IsDisposed: false }))
                {
                    throw Invariant("The canonical parent lost its actual completed observation or child owner.");
                }

                purpose.ValidateOwner(_owner.Protection);
                parent.RequireCanonicalParents();
            }
        }

        internal Exception? Release(
            Exception? failure,
            MySqlGraphMutationBoundary boundary
        )
        {
            var page = _page;
            _page = null;
            var root = _root;
            _root = null;
            _canonicalCompletion = CanonicalCompletion.None;
            var cleanup = GraphReadCleanup.Capture(page, null);

            if (cleanup is not null)
            {
                failure = MySqlGraphMutationCleanup.Append(boundary, failure, cleanup);
            }

            cleanup = GraphReadCleanup.Capture(root, null);

            if (cleanup is not null)
            {
                failure = MySqlGraphMutationCleanup.Append(boundary, failure, cleanup);
            }

            if (_canonicalParents is { } parents)
            {
                for (var index = parents.Count - 1; index >= 0; index--)
                {
                    var parent = parents[index];
                    parent._attachedTo = null;
                    failure = parent.Release(failure, boundary);
                }

                parents.Clear();
            }

            return failure;
        }

        private enum CanonicalCompletion { None, Page, Empty }
    }
}
