namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphHostProofStore
{
    internal sealed class Range
    {
        private readonly Domain? _featureDomain;

        private readonly GraphSourceDescriptor? _featureSource;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private readonly Dictionary<IProperty, object?> _values;

        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        internal Range(
            GraphBinding binding,
            IEntityType metadata,
            Dictionary<IProperty, object?> values
        )
            : this(binding, metadata, values, null, null) { }

        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        private Range(
            GraphBinding binding,
            IEntityType metadata,
            Dictionary<IProperty, object?> values,
            GraphKeyDescriptor? domainKey,
            GraphInstanceKey? domainOperand,
            Domain? featureDomain = null,
            GraphSourceDescriptor? featureSource = null
        )
        {
            MySqlGraphPhysicalReadBasis.Validate(metadata);
            Locator = metadata.FindPrimaryKey()
                    ?.Properties
                ?? metadata
                    .GetKeys()
                    .FirstOrDefault()
                    ?.Properties
                ?? throw Invariant("A physical Host range has no complete actual mapped locator.");

            MySqlGraphWriterSourceQuery.ValidateRawPhysicalLocator(Locator);
            Binding = binding;
            Table = new MySqlGraphMutationTable(metadata, binding.Context.GetService<ISqlGenerationHelper>());
            _values = values.ToDictionary(pair => pair.Key, pair => Snapshot(pair.Key, pair.Value));

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            ScopeProperties = Array.AsReadOnly(values.Keys.ToArray());
            DomainKey = domainKey;
            DomainOperand = domainOperand;
            _featureDomain = featureDomain;
            _featureSource = featureSource;
        }

        internal GraphKeyDescriptor? DomainKey { get; }
        internal GraphInstanceKey? DomainOperand { get; }
        internal GraphBinding Binding { get; }
        internal MySqlGraphMutationTable Table { get; }
        internal IReadOnlyList<IProperty> ScopeProperties { get; }
        internal IReadOnlyList<IProperty> Locator { get; }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal Dictionary<IProperty, object?> DetachedValues() => _values.ToDictionary(
            pair => pair.Key,
            pair => Snapshot(pair.Key, pair.Value));

        internal static Range ForKey(
            Domain request,
            IEntityType metadata,
            GraphKeyDescriptor? key
        ) => ForKey(request, metadata, key, null);

        /// <summary>Binds auxiliary metadata without turning a missing graph column into an unscoped read.</summary>
        internal static Range ForSource(
            Domain request,
            GraphSourceDescriptor source
        ) => ForKey(
            request,
            source.Metadata,
            source.GraphKey,
            GraphSourceScope.IsAuxiliary(source.Kind)
                ? source
                : null);

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private static Range ForKey(
            Domain request,
            IEntityType metadata,
            GraphKeyDescriptor? key,
            GraphSourceDescriptor? featureSource
        )
        {
            var values = new Dictionary<IProperty, object?>();
            var operand = request.DomainKey;

            if (key is not null)
            {
                var components = MySqlGraphProjection.Split(key, operand);

                for (var index = 0; index < components.Length; index++)
                {
                    if (key.Components[index].Property is { } property)
                    {
                        values.Add(property.Metadata, Snapshot(property.Metadata, components[index]));
                    }
                }
            }
            else if (request.Binding.Descriptor.FixedInstanceKey is null
                && featureSource is null)
            {
                throw Invariant("An unfixed physical Host range has no complete domain projection.");
            }

            return new Range(
                request.Binding,
                metadata,
                values,
                key,
                key is null
                    ? null
                    : operand,
                featureSource is null
                    ? null
                    : request,
                featureSource);
        }

        internal async Task DrainAsync(
            MySqlGraphMutationScope frame,
            CancellationToken cancellationToken,
            MySqlGraphFeatureProtection.Protection? features = null
        )
        {
            frame.RequireHostBinding(Binding);

            if (_featureDomain is { } domain
                && _featureSource is { } source)
            {
                // WHY: The shared producer already closed the actual parent/child range union.
                // Empty scope coordinates here are metadata, never permission for a child-table scan.
                domain.RequireFeatureRange(
                    features
                    ?? throw Invariant("An auxiliary Host range has no acquired native owner closure."),
                    frame,
                    source);

                return;
            }

            var index = await MySqlGraphNativeIndexQualification
                .QualifyIndexAsync(
                    frame,
                    Table,
                    ScopeProperties,
                    cancellationToken)
                .ConfigureAwait(false);

            // WHY: Draining the unfiltered physical range retains native record/next-key locks,
            // including an empty dependency range. No row population is retained in client memory.
            MySqlGraphNativeProtectionRead? read = null;
            Exception? failure = null;

            try
            {
                read = await MySqlGraphNativeProtectionRead
                    .OpenAsync(
                        frame,
                        Table,
                        Locator,
                        DetachedValues(),
                        index,
                        MySqlGraphWriterLock.Update,
                        cancellationToken)
                    .ConfigureAwait(false);

                while (await read
                    .ReadNativeAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    frame.Execution.AcquireTransition();
                }

                frame.Validate(cancellationToken);
            }
            catch (Exception primary)
            {
                failure = primary;
            }
            finally
            {
                failure = await MySqlGraphMutationCleanup
                    .DisposeAsync(frame.Boundary, read, failure)
                    .ConfigureAwait(false);
            }

            GraphReadCleanup.Throw(failure);

            if (read is null)
            {
                throw Invariant("The protected range has no completed actual native read.");
            }

            await read
                .CompleteAsync(cancellationToken)
                .ConfigureAwait(false);

            frame.Validate(cancellationToken);
        }
    }
}
