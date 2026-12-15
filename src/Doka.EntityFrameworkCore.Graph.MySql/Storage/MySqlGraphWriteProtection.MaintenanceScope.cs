namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWriteProtection
{
    /// <summary>Owns actual complete maintenance barriers and bounded current-source cursors.</summary>
    internal sealed class MaintenanceScope : IDisposable
    {
        private readonly List<CurrentSource> _sources = [];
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

        internal GenerationProtection.HeaderObservation Header => Protection.GenerationState.Header;

        internal IReadOnlyList<GenerationProtection.GenerationObservation> ObservedGenerations
            => Protection.GenerationState.ObservedGenerations;

        internal long EffectVersion => Protection._maintenanceEffectVersion;
        internal bool IsCurrentReadback { get; }

        internal int ShapeFormat => Protection.Shape.Format;
        internal ReadOnlyMemory<byte> ShapeDigest => Protection.Shape.Digest;
        internal ReadOnlyMemory<byte> ShapeDocument => Protection.Shape.Document;

        public void Dispose() => GraphReadCleanup.Throw(Release(null));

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
            var purpose =
                protection._canonicalPrincipals?.SingleOrDefault(read
                    => ReferenceEquals(read.Dependent, dependent) && ReferenceEquals(read.Endpoint, endpoint))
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

        /// <summary>Validates already captured proofs without acquiring a new ordinary baseline.</summary>
        internal Task ValidateCapturedProofsAsync(
            CancellationToken cancellationToken
        ) => Protection._sourceGuard?.ValidateCapturedProofsAsync(cancellationToken) ?? Task.CompletedTask;

        /// <summary>Requires the preacquired complete private range and installed storage qualification.</summary>
        internal Task RequireProofStorageAsync(
            GraphPrivateProofSchema.Binding binding,
            CancellationToken cancellationToken
        )
        {
            var protection = Protection;
            protection.Frame.Validate(cancellationToken);
            _ = protection.RequireProofStorage(binding);

            return Task.CompletedTask;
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
        internal Task RecheckInstanceAsync(
            CancellationToken cancellationToken
        ) => Protection.RequireGraphAsync(cancellationToken);

        /// <summary>Ends the mutating acquisition only after the exact native publication succeeded.</summary>
        internal void MarkPublished()
        {
            RequireRebuildGeneration(Protection.GenerationState.TargetGeneration ?? throw InvalidOperation());
            _published = true;
        }

        /// <summary>Attempts every owned cursor and protection cleanup without replacing an existing failure.</summary>
        private Exception? Release(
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
}
