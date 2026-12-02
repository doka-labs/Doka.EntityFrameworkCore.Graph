namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalDbMutationStore
{
    private sealed class BeforeImage : IDisposable
    {
        private readonly GraphExecutionScope _execution;
        private readonly Dictionary<IProperty, object?>? _values;
        private bool _disposed;
        private long _reserved;

        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        internal BeforeImage(
            GraphSourceDescriptor source,
            IReadOnlyDictionary<IProperty, object?> locator,
            IReadOnlyDictionary<IProperty, object?>? values,
            GraphExecutionScope execution
        )
        {
            Source = source;
            _execution = execution;
            _reserved = locator.Count + (values?.Count ?? 0) + 1L;
            execution.Retain(_reserved);

            try
            {
                Locator = locator.ToDictionary(
                    pair => pair.Key,
                    pair => GraphRelationalProjection.Snapshot(pair.Key, pair.Value));

                _values = values?.ToDictionary(
                    pair => pair.Key,
                    pair => GraphRelationalProjection.Snapshot(pair.Key, pair.Value));
            }
            catch
            {
                execution.Release(_reserved);

                throw;
            }
        }

        internal GraphSourceDescriptor Source { get; }
        internal Dictionary<IProperty, object?> Locator { get; }
        internal IReadOnlyDictionary<IProperty, object?>? Values => _values;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _execution.Release(_reserved);
        }

        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        internal void IncludeUnchangedFields(
            GraphRelationalMutationTable incoming,
            IReadOnlyDictionary<IProperty, object?>? values
        )
        {
            if (_values is null
                || values is null)
            {
                return;
            }

            var original = StoreObjectIdentifier.Create(Source.Metadata, StoreObjectType.Table)
                ?? throw Invariant("An original before-image lost its physical table.");

            foreach (var pair in values)
            {
                if (_values.ContainsKey(pair.Key))
                {
                    continue;
                }

                var column = pair.Key.GetColumnName(incoming.Store);
                var counterpart = Source
                        .Metadata
                        .GetProperties()
                        .SingleOrDefault(property =>
                            property.GetColumnName(original) == column)
                    ?? throw Invariant("A physical before-image alias lost a selected scalar counterpart.");

                if (_values.ContainsKey(counterpart))
                {
                    continue;
                }

                _execution.Retain(1);

                try
                {
                    var model = pair.Value;

                    if (counterpart.ClrType != pair.Key.ClrType)
                    {
                        var from = pair.Key.GetRelationalTypeMapping();
                        var to = counterpart.GetRelationalTypeMapping();
                        var provider = from.Converter is { } codec
                            ? codec.ConvertToProvider(model)
                            : model;

                        model = to.Converter is { } target
                            ? target.ConvertFromProvider(provider)
                            : provider;
                    }

                    _values.Add(counterpart, GraphRelationalProjection.Snapshot(counterpart, model));
                    _reserved++;
                }
                catch
                {
                    _execution.Release(1);

                    throw;
                }
            }
        }
    }
}
