namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Preserves actual native workset domains before common immutable descriptor capture.</summary>
internal abstract class GraphRelationalWorksetModelPolicy : IConventionSetPlugin
{
    private readonly GraphRelationalWorkspaceDialect _dialect;
    private readonly IRelationalTypeMappingSource _mappings;
    private readonly GraphRelationalModelPolicy _policy;

    protected GraphRelationalWorksetModelPolicy(
        IRelationalTypeMappingSource mappings,
        GraphRelationalModelPolicy policy,
        GraphRelationalWorkspaceDialect dialect
    )
    {
        _mappings = mappings;
        _policy = policy;
        _dialect = dialect;
    }

    /// <inheritdoc />
    public ConventionSet ModifyConventions(
        ConventionSet conventionSet
    )
    {
        ArgumentNullException.ThrowIfNull(conventionSet);

        if (conventionSet
            .ModelFinalizingConventions
            .OfType<FinalNativeConvention>()
            .Any())
        {
            return conventionSet;
        }

        var index = conventionSet.ModelFinalizingConventions.FindIndex(candidate =>
            candidate is GraphModelCaptureConvention);

        if (index < 0)
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.NativeFacetUnsupported,
                "Native workset finalization requires the common graph capture boundary.");
        }

        // WHY: The common reconciliation creates schema first; final source converters and
        // native facets are copied before immutable capture, without replacing provider conventions.
        conventionSet.ModelFinalizingConventions.Insert(index, new FinalNativeConvention(_mappings, _policy, _dialect));

        return conventionSet;
    }

    private sealed class FinalNativeConvention : IModelFinalizingConvention
    {
        private readonly GraphRelationalWorkspaceDialect _dialect;
        private readonly IRelationalTypeMappingSource _mappings;
        private readonly GraphRelationalModelPolicy _policy;

        public FinalNativeConvention(
            IRelationalTypeMappingSource mappings,
            GraphRelationalModelPolicy policy,
            GraphRelationalWorkspaceDialect dialect
        )
        {
            _mappings = mappings;
            _policy = policy;
            _dialect = dialect;
        }

        /// <inheritdoc />
        public void ProcessModelFinalizing(
            IConventionModelBuilder modelBuilder,
            IConventionContext<IConventionModelBuilder> context
        )
        {
            var model = modelBuilder.Metadata;
            var definitions = GraphModelCompiler.Bind(model, GraphDeclarationStore.Get((IMutableModel)model));

            foreach (var definition in definitions)
            {
                GraphWorksetModelConvention.ApplyAddresses(model, definition, _mappings);
                var prefix = GraphWorksetDescriptor.Name(definition.Identity) + ":";

                foreach (var entity in model
                    .GetEntityTypes()
                    .Where(entity =>
                        entity.Name.StartsWith(prefix, StringComparison.Ordinal)))
                {
                    foreach (var property in entity
                        .GetProperties()
                        .Where(property =>
                            property.FindAnnotation(GraphWorksetDescriptor.OperationalAnnotationName)
                                ?.Value is true))
                    {
                        _policy.SealOperationalMapping(property);
                    }
                }

                foreach (var source in definition.Sources)
                {
                    if (StoreObjectIdentifier.Create(source.EntityType, StoreObjectType.Table) is not { } table)
                    {
                        continue;
                    }

                    var address = model.FindEntityType(
                        GraphWorksetDescriptor.Name(definition.Identity)
                        + ":Address:"
                        + GraphWorksetDescriptor.Name(source.EntityType.Name));

                    var observed = model.FindEntityType(
                        GraphWorksetDescriptor.ObservedRowName(
                            GraphWorksetDescriptor.Name(definition.Identity),
                            source.Path));

                    CopyCollations(address, GraphWorksetDescriptor.NativeReadLayout(definition, source), source, table);
                    CopyCollations(observed, GraphWorksetDescriptor.AddressLayout(definition, source), source, table);
                }

                GraphWorksetModelLayout.Apply(
                    model,
                    definition,
                    properties => _policy.CanCreateOptionalIndex(
                        properties
                            .Cast<IConventionProperty>()
                            .ToArray()),
                    static message => new GraphMappingException(
                        GraphMappingFailureReason.NativeFacetUnsupported,
                        message));

                GraphRelationalResultLookupLayout.Apply(model, definition, _mappings, _dialect);
                GraphWorksetModelConvention.SealInstalledObserved(model, definition, _mappings);
            }
        }

        private void CopyCollations(
            IConventionEntityType? destination,
            IReadOnlyList<(IConventionProperty Origin, string Alias)> fields,
            GraphBoundSource source,
            StoreObjectIdentifier table
        )
        {
            if (destination is null)
            {
                return;
            }

            foreach (var field in fields)
            {
                var property = destination.FindProperty(field.Alias)
                    ?? throw new GraphMappingException(
                        GraphMappingFailureReason.NativeFacetUnsupported,
                        "A native workspace lost its actual source coordinate.");

                var facts = _policy
                    .CaptureProperty(source.EntityType, field.Origin)
                    .Single(fact =>
                        fact.TableName == table.Name && fact.Schema == table.Schema);

                property.SetCollation(facts.Collation);
            }
        }
    }
}
