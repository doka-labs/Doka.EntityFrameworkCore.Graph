namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWriteProtection
{
    /// <summary>Composes one stored original's tables, predicates and endpoint parts.</summary>
    private sealed class StoredOriginalBinder
    {
        private readonly List<string> _fromTables;
        private readonly MySqlGraphNativeReadDependency.RowInputs? _inputs;
        private readonly MySqlGraphWriteProtection _owner;
        private readonly List<MySqlGraphParameter> _parameters;
        private readonly List<string> _predicates = [];
        private readonly MySqlGraphWriterSourceQuery.BoundRoot _root;
        private readonly object?[] _row;
        private readonly MySqlGraphMutationTable _table;

        internal StoredOriginalBinder(
            MySqlGraphWriteProtection owner,
            MySqlGraphMutationTable table,
            MySqlGraphWriterSourceQuery.BoundRoot root,
            object?[] row,
            List<MySqlGraphParameter> parameters,
            MySqlGraphNativeReadDependency.RowInputs? inputs
        )
        {
            _owner = owner;
            _table = table;
            _root = root;
            _row = row;
            _parameters = parameters;
            _inputs = inputs;
            _fromTables = [$$"""{{table.Address}} AS {{owner.Quote("original")}}"""];
        }

        internal StoredOriginalSql Bind(
            GraphSourceDescriptor source
        )
        {
            var locator = source.Metadata.FindPrimaryKey()
                    ?.Properties
                ?? throw Invariant("A stored original requires its complete physical locator.");

            if (_inputs is null)
            {
                var values = locator.ToDictionary(property => property, property => _root.Value(_row, property));
                _predicates.Add(_table.Match(values, _parameters, "original"));
            }
            else
            {
                _inputs.RequireCurrent(_owner.Frame, _owner.Descriptor);

                if (_inputs.Count != locator.Count)
                {
                    throw Invariant("The genuine original row lost its complete native primary key.");
                }

                var uses = locator
                    .Select((property, index) => (index, property))
                    .ToArray();

                _predicates.Add(
                    MySqlGraphSourceQuery.NativeInputPredicate(_table, "original", _inputs, uses, _parameters));
            }

            var from = Parts(source.SourceKey!, "from");
            var to = Parts(source.TargetKey!, "to");

            return new StoredOriginalSql(
                _owner,
                _table,
                _parameters,
                _fromTables,
                _predicates,
                from,
                to);
        }

        private List<string> Parts(
            GraphKeyDescriptor endpoint,
            string alias
        )
        {
            var result = new List<string>(endpoint.Components.Count);

            if (endpoint.BindingKind is GraphEndpointBindingKind.PrincipalJoin)
            {
                var principal =
                    _owner.Descriptor.Sources.Single(candidate => candidate.Path == endpoint.PrincipalSourcePath);

                var principalTable = _owner.SourceWitnesses.ModelTable(principal.Metadata);

                _fromTables.Add($$"""{{principalTable.Address}} AS {{_owner.Quote(alias)}}""");
                if (_inputs is null)
                {
                    var address = new Dictionary<IProperty, object?>(endpoint.PrincipalKey.Count);

                    for (var index = 0; index < endpoint.PrincipalKey.Count; index++)
                    {
                        address.Add(
                            endpoint.PrincipalKey[index].Metadata,
                            _root.Value(_row, endpoint.DependentForeignKey[index].Metadata));
                    }

                    _predicates.Add(principalTable.Match(address, _parameters, alias));
                }
                else
                {
                    // WHY: BindStoredOriginalSqlCore appends endpoint.PrincipalKey entries directly in their existing
                    // traversal order.
                    // ReSharper disable once LoopCanBeConvertedToQuery
                    for (var index = 0; index < endpoint.PrincipalKey.Count; index++)
                    {
                        _predicates.Add(
                            $$"""
                            ({{
                                principalTable.Column(endpoint.PrincipalKey[index].Metadata, alias)
                            }} <=> {{
                                _table.Column(endpoint.DependentForeignKey[index].Metadata, "original")
                            }})
                            """);
                    }
                }

                // WHY: BindStoredOriginalSqlCore appends endpoint.Components entries directly in their existing
                // traversal order.
                // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
                for (var index = 0; index < endpoint.Components.Count; index++)
                {
                    var component = endpoint.Components[index];
                    result.Add(
                        component.Property is { } property
                            ? principalTable.Column(property.Metadata, alias)
                            : _owner.StoredParameter(component, component.Literal!.Value, _parameters));
                }
            }
            else if (endpoint.BindingKind is GraphEndpointBindingKind.Direct)
            {
                if (_inputs is null)
                {
                    var components = _root.Components(endpoint, _row);

                    for (var index = 0; index < endpoint.Components.Count; index++)
                    {
                        var component = endpoint.Components[index];
                        var nativeColumn = component.Property is { } property
                            ? _table.Column(property.Metadata, "original")
                            : null;

                        result.Add(_owner.StoredParameter(component, components[index], _parameters, nativeColumn));
                    }
                }
                else
                {
                    // WHY: BindStoredOriginalSqlCore appends endpoint.Components entries directly in their existing
                    // traversal order.
                    // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
                    for (var index = 0; index < endpoint.Components.Count; index++)
                    {
                        var component = endpoint.Components[index];
                        result.Add(
                            component.Property is { } property
                                ? _table.Column(property.Metadata, "original")
                                : _owner.StoredParameter(component, component.Literal!.Value, _parameters));
                    }
                }
            }
            else
            {
                throw Invariant("A captured original endpoint has an unknown native binding kind.");
            }

            return result;
        }
    }
}
