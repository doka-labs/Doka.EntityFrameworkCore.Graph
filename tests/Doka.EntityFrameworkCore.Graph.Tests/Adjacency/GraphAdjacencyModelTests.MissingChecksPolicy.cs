namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphAdjacencyModelTests
{
    private sealed class MissingChecksPolicy : IGraphProviderModelPolicy
    {
        private readonly IGraphProviderModelPolicy _native;
        private readonly string _variant;

        public MissingChecksPolicy(
            IGraphProviderModelPolicy native,
            string variant
        )
        {
            _native = native;
            _variant = variant;
        }

        public string ProviderName => _native.ProviderName;

        public void AddFinalizingConvention(
            ConventionSet conventions,
            IModelFinalizingConvention convention
        ) => _native.AddFinalizingConvention(conventions, convention);

        public void Qualify(
            GraphBoundDefinition definition
        ) => _native.Qualify(definition);

        /// <inheritdoc />
        public bool CanCreateOptionalIndex(
            IReadOnlyList<IConventionProperty> properties
        ) => _native.CanCreateOptionalIndex(properties);

        public GraphProviderModelFacts Capture(
            GraphBoundDefinition definition
        ) => _native.Capture(definition);

        public GraphNativeValueFacts CaptureFixedAddress(
            IConventionProperty property
        ) => _native.CaptureFixedAddress(property);

        public GraphNativeValueFacts CaptureLiteral(
            GraphConstantValue literal
        ) => _native.CaptureLiteral(literal);

        public bool IsServerIdentity(
            IConventionProperty property
        ) => _native.IsServerIdentity(property);

        public string SqlLiteral(
            RelationalTypeMapping mapping,
            object? value
        ) => _native.SqlLiteral(mapping, value);

        public bool RejectsSuppliedIdentity(
            IConventionProperty property
        ) => _native.RejectsSuppliedIdentity(property);

        public GraphNativeValueFacts CaptureAddressFamily(
            IReadOnlyList<GraphBoundKeyComponent> members
        ) => _native.CaptureAddressFamily(members);

        public string ComponentLiteralCheckSql(
            IConventionEntityType entity,
            IConventionProperty property,
            GraphConstantValue literal
        ) => _native.ComponentLiteralCheckSql(entity, property, literal);

        public string? OwnerKindCheckSql(
            IConventionEntityType entity,
            IConventionProperty property,
            GraphKind kind
        ) => _native.OwnerKindCheckSql(entity, property, kind);

        public bool ForeignKeyColumnsMatch(
            IConventionProperty dependent,
            IConventionProperty principal
        ) => _native.ForeignKeyColumnsMatch(dependent, principal);

        public bool OwnerKindColumnsMatch(
            IConventionProperty owner,
            IConventionProperty principal,
            GraphConstantValue directed,
            GraphConstantValue undirected
        ) => _native.OwnerKindColumnsMatch(owner, principal, directed, undirected);

        public string Fingerprint(
            GraphModelDescriptor descriptor
        ) => _native.Fingerprint(descriptor);

        public IReadOnlyList<GraphAdjacencyCheckRequirement> AdjacencyChecks(
            GraphBoundAdjacency adjacency
        )
        {
            var checks = _native.AdjacencyChecks(adjacency);

            return _variant switch
            {
                "empty" => [],
                "missing" => checks
                    .Skip(1)
                    .ToArray(),
                _ => checks
                    .Select((check, index) => index == 0
                        ? check with { Sql = string.Empty }
                        : check)
                    .ToArray(),
            };
        }
    }
}
